using System.Net.Sockets;

namespace DailyFinds;

/// <summary>What the bug hunt before the first public syncing found.</summary>
public class SyncHuntTests : SyncDevices
{
    private static DayPicks Later(Device device, string id) => new(device.Days.Today.AddDays(1), false, [PickKind.Song, PickKind.Artist, PickKind.Album], [Sample.Pick(id: id)], null, false);

    [Fact]
    public async Task OnlyOneSyncWaitsWhileAWindowIsOpen()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Connect(a); await Connect(b);
        a.Save("x"); await a.Syncing.Now(false);
        b.Busy = true;
        var all = Enumerable.Range(0, 30).Select(_ => b.Syncing.Now(false)).ToList();
        await Task.Delay(500);
        int before = cloud.Asked.Count;
        Volatile.Write(ref b.Busy, false);
        b.Library.MarkActive(b.Days.Today);
        await Task.WhenAll(all);
        Assert.Equal("x", b.Finds);
        Assert.InRange(cloud.Asked.Count - before, 1, 4);
        // What was changed last went out all the same.
        Assert.False(b.Syncing.Waiting);
    }

    [Fact]
    public async Task ADeviceWithAWindowOpenStillLetsOthersIn()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number());
        b.Busy = true;
        for (int turn = 0; turn < 12; turn++) { a.Save("x" + turn); await a.Syncing.Now(false); Assert.Null(a.Syncing.WifiProblem); }
        Assert.Equal("", b.Finds);
        Volatile.Write(ref b.Busy, false);
        await Until(() => b.Library.Finds.Count == 12);
    }

    [Fact]
    public void AYearOfDaysIsSavedInOneGo()
    {
        using var from = new TempFolder(); using var to = new TempFolder();
        var clock = new FastClock();
        var (one, two) = (new Library(from.Path), new Library(to.Path));
        var (first, second) = (new Sync(one, new(one, null!, Genres, clock)), new Sync(two, new(two, null!, Genres, clock)));
        first.TurnOn(false); second.TurnOn(true);
        for (int back = 1; back <= 150; back++)
        {
            var day = DateOnly.FromDateTime(clock.GetUtcNow().DateTime).AddDays(-back);
            one.AddDay(Sample.Day(day.ToString("yyyy-MM-dd"), Sample.Pick(id: "d" + back)));
            one.MarkActive(day);
        }
        byte[] sent = first.Export();
        int saved = 0;
        using var seen = new FileSystemWatcher(to.Path) { NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 65536, EnableRaisingEvents = true };
        seen.Created += (_, file) => { if (file.Name?.StartsWith(".saving-", StringComparison.Ordinal) == true) Interlocked.Increment(ref saved); };
        second.Import(sent);
        Assert.Equal((150, 150), (two.Days.Count, two.ActiveDates.Count));
        Thread.Sleep(500);
        Assert.InRange(saved, 2, 12);
        Assert.Equal((150, 150), (new Library(to.Path).Days.Count, new Library(to.Path).ActiveDates.Count));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ADayShownElsewhereStaysAfterOtherChoices(bool google)
    {
        var (a, b) = (Make("A"), Make("B"));
        foreach (var device in new[] { a, b }) if (google) await ConnectGoogle(device); else await Connect(device);
        b.Library.AddDay(Later(b, "shown"));
        await b.Syncing.Now(false); await a.Syncing.Now(false);
        Assert.True(a.Library.Prepared!.Shown);
        // The other device is off from here on, and its file is not read again.
        a.Library.SaveBlocks([new(BlockTarget.Song, "other", "Something")]);
        clock.By = TimeSpan.FromDays(1);
        Assert.Equal("shown", a.Days.Ready()?.Picks[0].Id);
    }

    [Fact]
    public async Task AFilledGapIsStillOfADayThatWasShown()
    {
        using var folder = new TempFolder();
        var clock = new FastClock();
        var library = new Library(folder.Path);
        library.SaveChoices(Choices.Default);
        var days = new DayService(library, new Picker(FakeMusic.Endless(), Genres, new Random(1)), Genres, clock);
        await days.GetToday(default);
        library.SavePrepared(new(days.Fingerprint(), new(days.Today.AddDays(1), false, [PickKind.Song, PickKind.Artist, PickKind.Album], [Sample.Pick(id: "shown")], null, false), Shown: true));
        await days.PrepareTomorrow(default);
        Assert.True(library.Prepared!.Day.Picks.Count > 1);
        Assert.True(library.Prepared.Shown);
    }

    [Fact]
    public void ABrokenConnectionIsSaidInPlainWords() =>
        Assert.Equal("The other device could not be reached, or the connection broke.",
            Syncing.Explain(new IOException("Unable to read data from the transport connection.", new SocketException(10054))));
}
