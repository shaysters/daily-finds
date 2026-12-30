using System.IO.Compression;
using System.Text;

namespace DailyFinds;

public class SyncReviewTests : IDisposable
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
        internal Action? Hook; internal DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() { Hook?.Invoke(); return Now; }
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public SyncReviewTests() { one = Make(); two = Make(); }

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


    private static readonly DateOnly D29 = new(2026, 12, 29), D30 = new(2026, 12, 30);
    private static byte[] Doc(Device d, Func<SyncDoc, SyncDoc> change)
    {
        var o = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        using var zip = new GZipStream(new MemoryStream(d.Sync.Export()), CompressionMode.Decompress);
        return Zip(System.Text.Json.JsonSerializer.Serialize(change(System.Text.Json.JsonSerializer.Deserialize<SyncDoc>(zip, o)!), o));
    }

    [Fact] public void TheLastFindCanBeRemovedOnANewDevice()
    {
        one.Save("a"); Connect(); Later(one, two);
        two.Remove("a"); Assert.Equal("", two.Finds);
        Exchange(one, two);
        Assert.Equal("", two.Finds); Assert.Equal("", one.Finds);
    }
    [Fact] public void TheLastNeverAgainCanBeUndoneOnANewDevice()
    {
        one.Library.SaveBlocks([new(BlockTarget.Artist, "x", "X")]); Connect(); Later(one, two);
        two.Library.SaveBlocks([]); Exchange(one, two);
        Assert.Empty(two.Library.Blocks);
    }
    [Fact] public void ALostFileIsPutRightBeforeAnythingIsSaved()
    {
        one.Save("a"); one.Save("b"); Connect();
        File.Delete(two.Folder.File("Finds.json")); two.Restart(); Later(one, two);
        two.Save("z"); Exchange(one, two);
        Assert.Equal("a b z", one.Finds);
    }
    [Fact] public void ALostFileIsPutRightAlsoAfterMoreRestarts()
    {
        one.Library.SaveBlocks([new(BlockTarget.Artist, "x", "X"), new(BlockTarget.Artist, "y", "Y")]); Connect();
        File.Delete(two.Folder.File("Blocks.json")); two.Restart(); Later(one, two);
        two.Library.Never(new(BlockTarget.Artist, "z", "Z")); two.Restart(); Exchange(one, two);
        Assert.Equal(3, one.Library.Blocks.Count);
    }
    [Fact] public void LostChoicesAreNotSentAsNewOnes()
    {
        one.Library.SaveChoices(Choices.Default with { AllGenres = false, GenreIds = ["g1"] }); Connect();
        File.Delete(two.Folder.File("Choices.json")); two.Restart(); Later(one, two); Exchange(one, two);
        Assert.False(one.Library.Choices.AllGenres);
    }
    [Fact] public void JoiningKeepsAFindTheOthersRemovedLongAgo()
    {
        one.Save("a"); one.Save("c"); Connect(); Later(one, two); one.Remove("a"); Exchange(one, two);
        var three = Make(); Later(one, two, three); three.Save("a", "my own note"); three.Save("b"); three.Sync.TurnOn(true);
        Exchange(one, three);
        Assert.Equal("a=my own note b c", three.Finds);
        Exchange(one, three); Exchange(one, two);
        Assert.Equal(three.Finds, one.Finds); Assert.Equal(three.Finds, two.Finds);
    }
    [Fact] public void JoiningKeepsANeverAgainTheOthersUndid()
    {
        one.Library.SaveBlocks([new(BlockTarget.Artist, "x", "X"), new(BlockTarget.Artist, "y", "Y")]); Connect(); Later(one, two);
        one.Library.SaveBlocks(one.Library.Blocks.Where(b => b.Id != "x")); Exchange(one, two);
        var three = Make(); three.Library.SaveBlocks([new(BlockTarget.Artist, "x", "X")]); three.Sync.TurnOn(true); Exchange(one, three);
        Assert.Contains(three.Library.Blocks, b => b.Id == "x");
    }
    [Fact] public void JoiningNeverLosesANoteToAnEmptyOne()
    {
        one.Library.Keep(Sample.Pick(id: "a"), new(2026, 12, 1), "a long personal note"); two.Library.Keep(Sample.Pick(id: "a"), new(2026, 12, 2), "");
        Connect();
        Assert.Equal("a=a long personal note", one.Finds);
    }
    [Fact] public void TomorrowIsTheSameWhateverTheOrderOfNeverAgain()
    {
        one.Library.SaveBlocks([new(BlockTarget.Artist, "x", "X")]); two.Library.SaveBlocks([new(BlockTarget.Artist, "y", "Y")]); Connect(); Exchange(one, two);
        one.Library.SavePrepared(new(one.Days.Fingerprint(), Sample.Day("2026-12-30", Sample.Pick(id: "s1"))));
        two.Library.SavePrepared(new(two.Days.Fingerprint(), Sample.Day("2026-12-30", Sample.Pick(id: "s0"))));
        Exchange(one, two); Exchange(one, two);
        one.Time.Now += TimeSpan.FromHours(13); two.Time.Now += TimeSpan.FromHours(13);
        Assert.Equal(one.Days.Ready()!.Picks[0].Id, two.Days.Ready()!.Picks[0].Id);
    }
    [Fact] public void SyncingAndSearchingNeverWaitForEachOther()
    {
        Connect(); byte[] doc = one.Sync.Export();
        two.Library.SavePrepared(new(two.Days.Fingerprint(), Sample.Day("2026-12-29", Sample.Pick(id: "s1"))));
        using var inside = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
        Thread? background = null;
        two.Time.Hook = () => { if (Thread.CurrentThread == background) { inside.Set(); go.Wait(); } };
        background = new Thread(() => two.Days.Ready()) { IsBackground = true };
        var window = new Thread(() => two.Sync.Import(doc)) { IsBackground = true };
        background.Start(); inside.Wait(); window.Start(); Thread.Sleep(1000); go.Set();
        Assert.True(window.Join(8000), "Import never finished"); Assert.True(background.Join(1000));
    }
    [Fact] public async Task PreparingKeepsWhatAnotherDeviceHasShown()
    {
        Connect();
        using var inside = new SemaphoreSlim(0); using var go = new SemaphoreSlim(0); int once = 0;
        var music = new FakeMusic { Genre = (_, _, _) => { if (Interlocked.Exchange(ref once, 1) == 0) { inside.Release(); go.Wait(); } return [FakeMusic.Item(), FakeMusic.Item()]; } };
        two.Library.AddDay(Sample.Day("2026-12-29", Sample.Pick(id: "t")));
        var days = new DayService(two.Library, new Picker(music, Genres, new Random(1)), Genres, two.Time); var sync = new Sync(two.Library, days);
        one.Time.Now += TimeSpan.FromHours(13); one.Library.AddDay(Sample.Day("2026-12-30", Sample.Pick(id: "s1"), Sample.Pick(PickKind.Artist, "s2"), Sample.Pick(PickKind.Album, "s3")));
        var preparing = Task.Run(() => days.PrepareTomorrow(default)); await inside.WaitAsync();
        sync.Import(one.Sync.Export()); Assert.Equal("s1", two.Library.Prepared!.Day.Picks[0].Id);
        go.Release(); await preparing;
        two.Time.Now += TimeSpan.FromHours(13);
        Assert.Equal("s1", days.Ready()!.Picks[0].Id);
    }
    [Fact] public async Task MissedDaysCanArriveDuringTheSearch()
    {
        Connect();
        two.Library.AddDay(Sample.Day("2026-12-25", Sample.Pick(id: "t")));
        foreach (var d in new[] { "2026-12-27", "2026-12-28" }) one.Library.AddDay(Sample.Day(d, Sample.Pick(id: d)) with { Wanted = [PickKind.Song] });
        using var inside = new SemaphoreSlim(0); using var go = new SemaphoreSlim(0); int once = 0;
        var music = new FakeMusic { Genre = (_, _, _) => { if (Interlocked.Exchange(ref once, 1) == 0) { inside.Release(); go.Wait(); } return [FakeMusic.Item(), FakeMusic.Item()]; } };
        var days = new DayService(two.Library, new Picker(music, Genres, new Random(1)), Genres, two.Time); var sync = new Sync(two.Library, days);
        var filling = Task.Run(() => days.FillMissedDays(default)); await inside.WaitAsync();
        sync.Import(one.Sync.Export()); go.Release(); await filling;
    }
    [Fact] public void ABrokenDayIsRefused()
    {
        Connect();
        byte[] bad = Doc(one, d => d with { Days = [Sample.Day("2026-12-28", Sample.Pick(id: "q"), null!)] });
        var e = Record.Exception(() => two.Sync.Import(bad)); two.Restart();
        Assert.Empty(two.Library.DamagedFiles);
        var later = Record.Exception(() => { two.Library.AddDay(Sample.Day("2026-12-29", Sample.Pick(id: "s"))); two.Library.SavePrepared(new(two.Days.Fingerprint(), Sample.Day("2026-12-30", Sample.Pick(id: "n")))); two.Time.Now += TimeSpan.FromDays(1); two.Days.Ready(); });
        Assert.True(e is InvalidDataException && later == null, $"import: {e?.GetType().Name ?? "accepted"}; afterwards Ready: {later?.GetType().Name ?? "fine"}");
    }
    [Fact] public void AnImpossibleTimeIsRefused()
    {
        one.Save("a"); Connect();
        Assert.Throws<InvalidDataException>(() => two.Sync.Import(Doc(one, d => d with { Finds = d.Finds.SetItem("Song:a", d.Finds["Song:a"] with { At = long.MaxValue }) })));
        Exchange(one, two); Later(one, two); two.Remove("a"); Exchange(one, two);
        Assert.Equal("", two.Finds);
    }
    [Fact] public void ImportingCutOffHalfwayUndoesNothing()
    {
        one.Save("a", "1"); Connect(); Later(one, two);
        one.Library.Keep(Sample.Pick(id: "a"), D29, "2");
        string finds = File.ReadAllText(two.Folder.File("Finds.json"));
        two.Sync.Import(one.Sync.Export()); File.WriteAllText(two.Folder.File("Finds.json"), finds); // stopped just before the finds were saved
        Later(one, two); one.Library.Keep(Sample.Pick(id: "a"), D29, "3 newest"); one.Sync.Export();
        Later(one, two); two.Restart(); Exchange(one, two);
        Assert.Equal("a=3 newest", one.Finds);
    }
    [Fact] public void TurningItOnTwiceForgetsNothing()
    {
        one.Save("a"); one.Save("b"); Connect(); Later(one, two); one.Remove("a"); one.Sync.TurnOn(false); Exchange(one, two);
        Assert.Equal("b", one.Finds);
    }
    [Fact] public void AWindowCanRemoveAFindAfterSyncing()
    {
        one.Save("a"); one.Save("b"); Connect(); two.Restart(); var held = two.Library.Finds[0];
        Later(one, two); one.Save("c"); Exchange(one, two);
        two.Library.Remove(held.Pick);
        Assert.Equal("b c", two.Finds);
    }
    [Fact] public void AnOlderBackupRemovesNothing()
    {
        one.Save("a"); Connect(); string backup = File.ReadAllText(two.Folder.File("Finds.json"));
        Later(one, two); one.Save("b"); one.Save("c"); Exchange(one, two);
        File.WriteAllText(two.Folder.File("Finds.json"), backup); two.Restart(); Later(one, two); Exchange(one, two);
        Assert.Equal("a b c", one.Finds);
    }
    [Fact] public void TwoPicksOfOneKindAreRefused()
    {
        two.Library.AddDay(Sample.Day("2026-12-29", Sample.Pick(id: "s"))); Connect();
        var e = Record.Exception(() => two.Sync.Import(Doc(one, d => d with { Days = [Sample.Day("2026-12-29", Sample.Pick(PickKind.Artist, "x"), Sample.Pick(PickKind.Artist, "y"))] })));
        Assert.IsType<InvalidDataException>(e);
    }

    [Fact] public void WhatCouldBreakTheAppLaterIsRefusedAndChangesNothing()
    {
        one.Save("a"); Connect(); string log = File.ReadAllText(two.Folder.File("Sync.json"));
        var pick = Sample.Pick(id: "q"); var find = new Find(pick, D29, "");
        Func<SyncDoc, SyncDoc>[] wrong =
        [
            d => d with { Finds = d.Finds.SetItem("Song:other", new(5, find)) },
            d => d with { Finds = d.Finds.SetItem("Song:q", null!) },
            d => d with { Finds = d.Finds.SetItem("Song:q", new(-1, find)) },
            d => d with { Finds = d.Finds.SetItem("Song:q", new(5, find with { Pick = pick with { ArtistIds = [null!] } })) },
            d => d with { Finds = d.Finds.SetItem("Song:q", new(5, find with { Pick = pick with { Links = new Dictionary<string, string> { ["x"] = null! } } })) },
            d => d with { Finds = d.Finds.SetItem("99:q", new(5, find with { Pick = pick with { Kind = (PickKind)99 } })) },
            d => d with { Blocks = d.Blocks.SetItem("99:q", new(5, new((BlockTarget)99, "q", "Q"))) },
            d => d with { Choices = new(long.MaxValue / 2, Choices.Default with { Platforms = [null!] }) },
            d => d with { Choices = new(long.MaxValue / 2, Choices.Default with { Popularity = (Popularity)99 }) },
            d => d with { Choices = new(long.MaxValue / 2, null) },
            d => d with { Days = [Sample.Day("2026-12-28", pick), Sample.Day("2026-12-28", pick)] },
            d => d with { Days = [Sample.Day("2026-12-28", pick) with { Wanted = [] }] },
            d => d with { Days = [null!] },
            d => d with { Next = new("x", Sample.Day("2026-12-30", null!)) }
        ];
        for (int i = 0; i < wrong.Length; i++) Assert.True(Record.Exception(() => two.Sync.Import(Doc(one, wrong[i]))) is InvalidDataException, $"{i}");
        Assert.Equal(log, File.ReadAllText(two.Folder.File("Sync.json"))); Assert.Equal("a", two.Finds);
    }

    [Fact] public void AFindThatCannotBeSavedIsNotSent()
    {
        one.Save("a"); Connect(); Later(one, two);
        using (File.Open(two.Folder.File("Finds.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (!OperatingSystem.IsWindows()) return;
            Assert.ThrowsAny<Exception>(() => two.Remove("a"));
        }
        Exchange(one, two);
        Assert.Equal("a", one.Finds); Assert.Equal("a", two.Finds);
    }

    /// <summary>Days go by with everything the app does, while another device keeps sending.</summary>
    [Fact] public async Task SyncingDuringEverySearchLosesNoPicks()
    {
        Connect();
        var days = new DayService(two.Library, new Picker(FakeMusic.Endless(), Genres, new Random(1)), Genres, two.Time); var sync = new Sync(two.Library, days);
        var shown = new List<DayPicks>();
        var living = Task.Run(async () =>
        {
            for (int day = 0; day < 12; day++)
            {
                shown.Add((await days.GetToday(default)).Day!);
                await days.FillMissing(default); await days.PrepareTomorrow(default);
                two.Library.Keep(Sample.Pick(id: "day" + day), days.Today, "");
                two.Time.Now += TimeSpan.FromDays(day % 4 == 3 ? 3 : 1);
                await days.FillMissedDays(default);
            }
        });
        var syncing = Task.Run(() =>
        {
            for (int turn = 0; !living.IsCompleted; turn++)
            {
                one.Time.Now = two.Time.Now; one.Save("other" + turn % 5, "n" + turn);
                if (one.Library.Day(one.Days.Today) == null) one.Library.AddDay(new(one.Days.Today, false, [PickKind.Song], [Sample.Pick(id: "o" + turn)], null, false));
                sync.Import(one.Sync.Export()); one.Sync.Import(sync.Export());
            }
        });
        await Task.WhenAll(living, syncing).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(12, shown.Count);
        foreach (var day in shown) foreach (var pick in day.Picks) Assert.Equal(pick.Id, two.Library.Day(day.Date)!.Picks.First(row => row.Kind == pick.Kind).Id);
        for (int day = 0; day < 12; day++) Assert.Contains("day" + day, two.Finds.Split(' '));
    }

    private static byte[] Zip(string text)
    {
        using var made = new MemoryStream();
        using (var zip = new GZipStream(made, CompressionLevel.Fastest)) zip.Write(Encoding.UTF8.GetBytes(text));
        return made.ToArray();
    }
}
