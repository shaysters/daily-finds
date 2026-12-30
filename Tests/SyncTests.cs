using System.IO.Compression;
using System.Text;

namespace DailyFinds;

public class SyncTests : IDisposable
{
    private static readonly GenreCatalogue Genres = new([new("g1", "dream pop", "Rock", [], 100, null), new("g2", "samba", "Brazilian", [], 100, null)]);
    private readonly List<Device> made = [];
    private readonly Device one, two;

    /// <summary>A whole device of its own, with its own folder and clock.</summary>
    private sealed class Device : IDisposable
    {
        internal readonly TempFolder Folder = new();
        internal readonly FakeTime Time = new();
        internal Library Library;
        internal DayService Days;
        internal Sync Sync;

        internal Device() => Restart();

        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Library), nameof(Days), nameof(Sync))]
        internal void Restart()
        {
            Library = new(Folder.Path, Time);
            Days = new(Library, null!, Genres, Time);
            Sync = new(Library, Days);
        }

        internal void Save(string id, string note = "") => Library.Keep(Sample.Pick(id: id), Days.Today, note);
        internal void Remove(string id) => Library.SaveFinds(Library.Finds.Where(find => find.Pick.Id != id));
        internal string Finds => string.Join(' ', Library.Finds.Select(find => find.Pick.Id + (find.Note == "" ? "" : "=" + find.Note)).Order());
        public void Dispose() => Folder.Dispose();
    }

    private sealed class FakeTime : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public SyncTests() { one = Make(); two = Make(); }

    private Device Make() { var device = new Device(); made.Add(device); return device; }
    public void Dispose() { foreach (var device in made) device.Dispose(); }

    private void Connect() { one.Sync.TurnOn(false); two.Sync.TurnOn(true); Exchange(one, two); }

    private static void Exchange(Device a, Device b)
    {
        byte[] fromA = a.Sync.Export(), fromB = b.Sync.Export();
        a.Sync.Import(fromB);
        b.Sync.Import(fromA);
    }

    private static void Later(params Device[] devices) { foreach (var device in devices) device.Time.Now += TimeSpan.FromMinutes(1); }

    [Fact]
    public void ConnectingPutsBothFindsTogether()
    {
        one.Save("a", "mine"); two.Save("b"); two.Save("a");
        Connect();
        Assert.Equal("a=mine b", one.Finds);
        Assert.Equal(one.Finds, two.Finds);
    }

    [Fact]
    public void ARemovedFindStaysRemovedAndCanBeSavedAgain()
    {
        one.Save("a"); one.Save("b"); Connect();
        Later(one, two); two.Remove("a");
        Exchange(one, two); Exchange(one, two);
        Assert.Equal("b", one.Finds);
        Assert.Equal("b", two.Finds);
        Later(one, two); one.Save("a", "again");
        Exchange(one, two);
        Assert.Equal("a=again b", two.Finds);
    }

    [Fact]
    public void TheNewestNoteWinsWhoeverSyncsFirst()
    {
        one.Save("a"); Connect();
        Later(one, two); one.Library.Keep(Sample.Pick(id: "a"), one.Days.Today, "old"); one.Sync.Export();
        Later(one, two); two.Library.Keep(Sample.Pick(id: "a"), two.Days.Today, "new"); two.Sync.Export();
        Exchange(two, one);
        Assert.Equal("a=new", one.Finds);
        Assert.Equal("a=new", two.Finds);
    }

    [Fact]
    public void AChangeAfterSyncingWinsAlsoWithAClockThatIsBehind()
    {
        one.Time.Now += TimeSpan.FromHours(3);
        Connect();
        one.Save("a", "from the fast clock"); Exchange(one, two);
        two.Library.Keep(Sample.Pick(id: "a"), two.Days.Today, "later, on the slow clock"); Exchange(one, two);
        Assert.Equal("a=later, on the slow clock", one.Finds);
    }

    [Fact]
    public void AtTheSameMomentAllDevicesChooseTheSame()
    {
        one.Save("a"); Connect();
        one.Library.Keep(Sample.Pick(id: "a"), one.Days.Today, "x"); two.Library.Keep(Sample.Pick(id: "a"), two.Days.Today, "y");
        Exchange(one, two);
        Assert.Equal(one.Finds, two.Finds);
    }

    [Fact]
    public void ThreeDevicesAgreeWithoutAllMeeting()
    {
        var three = Make();
        one.Save("a"); Connect(); three.Sync.TurnOn(true); three.Save("c"); Exchange(two, three);
        Later(one, two, three); three.Remove("a"); Exchange(three, two); Exchange(two, one); Exchange(two, three);
        Assert.Equal("c", one.Finds);
        Assert.Equal("c", two.Finds);
        Assert.Equal("c", three.Finds);
    }

    [Fact]
    public void TheJoiningDeviceTakesTheMusicChoicesAndKeepsItsOwnRest()
    {
        one.Library.SaveChoices(Choices.Default with { AllGenres = false, GenreIds = ["g1"], Notify = true });
        two.Time.Now += TimeSpan.FromMinutes(30);
        two.Library.SaveChoices(Choices.Default with { Popularity = Popularity.RadioHits, Appearance = AppearanceMode.Dark });
        Connect();
        Assert.Equal(["g1"], two.Library.Choices.GenreIds);
        Assert.Equal(Popularity.Balanced, two.Library.Choices.Popularity);
        Assert.Equal(AppearanceMode.Dark, two.Library.Choices.Appearance);
        Assert.False(two.Library.Choices.Notify);
        Assert.True(one.Library.Choices.Notify);
        two.Time.Now += TimeSpan.FromMinutes(1); two.Library.SaveChoices(two.Library.Choices with { Lyrics = LyricsChoice.NonExplicitOnly }); Exchange(one, two);
        Assert.Equal(LyricsChoice.NonExplicitOnly, one.Library.Choices.Lyrics);
    }

    [Fact]
    public void RestartingChangesNothing()
    {
        one.Library.SaveChoices(Choices.Default with { AllGenres = false, GenreIds = ["g1", "g2"], Eras = [1990, 2000, 1950] }); one.Save("a"); Connect();
        long before = two.Library.SyncLog!.Choices.At;
        two.Restart(); Later(two); two.Sync.Export();
        Assert.Equal(before, two.Library.SyncLog!.Choices.At);
        Assert.Equal("a", two.Finds);
    }

    [Fact]
    public void NeverAgainIsSharedAndCanBeUndone()
    {
        one.Library.SaveBlocks([new(BlockTarget.Artist, "x", "X")]); two.Library.SaveBlocks([new(BlockTarget.Genre, "g2", "samba")]); Connect();
        Assert.Equal(2, one.Library.Blocks.Count);
        Later(one, two); two.Library.SaveBlocks(two.Library.Blocks.Where(block => block.Id != "x")); Exchange(one, two);
        Assert.Equal("g2", Assert.Single(one.Library.Blocks).Id);
    }

    [Fact]
    public void ALostOrDamagedFindsFileRemovesNothingElsewhere()
    {
        one.Save("a"); Connect();
        File.Delete(two.Folder.File("Finds.json")); two.Restart(); Later(two); Exchange(one, two);
        Assert.Equal("a", one.Finds);
        Assert.Equal("a", two.Finds);
        File.WriteAllText(two.Folder.File("Finds.json"), "{"); two.Restart();
        Assert.Throws<InvalidDataException>(two.Sync.Export);
        Assert.Throws<InvalidDataException>(() => two.Sync.Import(one.Sync.Export()));
    }

    [Fact]
    public void ShownPicksNeverChangeAndOnlyEmptyRowsAreFilled()
    {
        one.Library.AddDay(Sample.Day("2026-12-29", Sample.Pick(id: "s1"), Sample.Pick(PickKind.Artist, "a1")) with { OnThisDay = Sample.Pick(PickKind.Album, "o1"), OnThisDayDone = true });
        two.Library.AddDay(Sample.Day("2026-12-29", Sample.Pick(id: "s2")));
        one.Library.AddDay(Sample.Day("2026-12-27", Sample.Pick(id: "s3")));
        Connect();
        Assert.Equal(["s2", "a1"], two.Library.Day(new(2026, 12, 29))!.Picks.Select(pick => pick.Id));
        Assert.Equal("o1", two.Library.Day(new(2026, 12, 29))!.OnThisDay!.Id);
        Assert.Equal(["s1", "a1"], one.Library.Day(new(2026, 12, 29))!.Picks.Select(pick => pick.Id));
        Assert.Equal("s3", two.Library.Day(new(2026, 12, 27))!.Picks[0].Id);
    }

    [Fact]
    public void ADeviceThatIsAheadDoesNotOpenTomorrowEarly()
    {
        Connect();
        one.Time.Now += TimeSpan.FromHours(13);
        one.Library.AddDay(Sample.Day("2026-12-30", Sample.Pick(id: "s1")));
        Exchange(one, two);
        Assert.Equal(new(2026, 12, 29), two.Days.Today);
        Assert.Null(two.Days.Ready());
        two.Time.Now += TimeSpan.FromHours(13);
        Assert.Equal("s1", two.Days.Ready()!.Picks[0].Id);
    }

    [Fact]
    public void WhatIsReadyForTomorrowBecomesTheSame()
    {
        Connect();
        one.Library.SavePrepared(new(one.Days.Fingerprint(), Sample.Day("2026-12-30", Sample.Pick(id: "s1"), Sample.Pick(PickKind.Artist, "a1"))));
        two.Library.SavePrepared(new(two.Days.Fingerprint(), Sample.Day("2026-12-30", Sample.Pick(id: "s0"), Sample.Pick(PickKind.Artist, "a0"))));
        Exchange(one, two);
        Assert.Equal("s0", one.Library.Prepared!.Day.Picks[0].Id);
        Assert.Equal("s0", two.Library.Prepared!.Day.Picks[0].Id);
        // One of them opens it first, and it stays that way everywhere.
        one.Time.Now += TimeSpan.FromHours(13); one.Days.Ready(); Exchange(one, two); two.Time.Now += TimeSpan.FromHours(13);
        Assert.Equal(one.Days.Ready()!.Picks.Select(pick => pick.Id), two.Days.Ready()!.Picks.Select(pick => pick.Id));
    }

    [Fact]
    public void TheStreakIsShared()
    {
        one.Library.MarkActive(new(2026, 12, 28)); two.Library.MarkActive(new(2026, 12, 29)); Connect();
        Assert.Equal([new(2026, 12, 28), new(2026, 12, 29)], one.Library.ActiveDates);
        Assert.Equal(one.Library.ActiveDates, two.Library.ActiveDates);
    }

    [Fact]
    public void SomethingNewerOrBrokenChangesNothing()
    {
        one.Save("a"); Connect();
        Assert.Throws<SyncTooNewException>(() => one.Sync.Import(Zip("""{"Format":2,"Other":1}""")));
        foreach (string text in new[] { "", "null", "{}", "[]", "{\"Format\":1}", "{\"Format\":\"x\"}" }) Assert.Throws<InvalidDataException>(() => one.Sync.Import(Zip(text)));
        Assert.Throws<InvalidDataException>(() => one.Sync.Import([1, 2, 3, 4]));
        Assert.Equal("a", one.Finds);
    }

    [Fact]
    public void TurningItOffKeepsEverything()
    {
        one.Save("a"); Connect(); two.Sync.TurnOff();
        Assert.False(two.Sync.On);
        Assert.Equal("a", two.Finds);
    }

    /// <summary>Hundreds of changes in any order, with devices that are often apart. What was done last to each find is what all of them must have.</summary>
    [Fact]
    public void WhateverHappensTheLastChangeCountsEverywhere()
    {
        for (int seed = 0; seed < 8; seed++)
        {
            var random = new Random(seed);
            Device[] all = [Make(), Make(), Make()];
            for (int i = 0; i < 3; i++) all[i].Sync.TurnOn(i > 0);
            Around(all);
            var right = new Dictionary<string, string?>();
            for (int turn = 0; turn < 60; turn++)
            {
                foreach (var each in all) each.Time.Now += TimeSpan.FromSeconds(1);
                var device = all[random.Next(3)];
                string id = random.Next(6).ToString();
                switch (random.Next(5))
                {
                    case 0: if (device.Library.Finds.Any(find => find.Pick.Id == id)) right[id] = null; device.Remove(id); break;
                    case 1: Exchange(device, all[(Array.IndexOf(all, device) + 1) % 3]); break;
                    case 2: device.Restart(); break;
                    default: device.Save(id, "n" + turn); right[id] = "n" + turn; break;
                }
            }
            Around(all);
            string expected = string.Join(' ', right.Where(row => row.Value != null).Select(row => row.Key + "=" + row.Value).Order());
            foreach (var device in all) Assert.Equal(expected, device.Finds);
        }

        static void Around(Device[] all) { for (int round = 0; round < 2; round++) { Exchange(all[0], all[1]); Exchange(all[1], all[2]); Exchange(all[2], all[0]); } }
    }

    private static byte[] Zip(string text)
    {
        using var made = new MemoryStream();
        using (var zip = new GZipStream(made, CompressionLevel.Fastest)) zip.Write(Encoding.UTF8.GetBytes(text));
        return made.ToArray();
    }
}
