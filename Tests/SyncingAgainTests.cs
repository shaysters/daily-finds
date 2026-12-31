using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DailyFinds;

/// <summary>What a second look at syncing found.</summary>
public class SyncingAgainTests : SyncDevices
{
    private static Prepared Ready(Device device, int days, string id) => new(device.Days.Fingerprint(), new(device.Days.Today.AddDays(days), false, [PickKind.Song, PickKind.Artist, PickKind.Album], [Sample.Pick(id: id)], null, false));

    [Fact]
    public async Task PicksReadyYesterdayInTheCopyAreUsedToday()
    {
        var (a, b) = (Make("PC"), Make("Phone"));
        await Connect(a); await Connect(b);
        a.Library.SavePrepared(Ready(a, 1, "evening"));
        await a.Syncing.Now(false);
        clock.By = TimeSpan.FromDays(1);
        b.Restart(); await b.Syncing.Now(false);
        // Without this, it would now look for picks of its own.
        Assert.Equal("evening", b.Days.Ready()?.Picks[0].Id);
        a.Restart(); a.Days.Ready(); await a.Syncing.Now(false);
        Assert.Equal("evening", a.Library.Day(a.Days.Today)?.Picks[0].Id);
    }

    [Fact]
    public async Task TomorrowsPicksAndTheStreakAreSentSoon()
    {
        var a = Make("A"); await Connect(a); await a.Syncing.Start();
        int before = cloud.Uploads;
        a.Library.SavePrepared(Ready(a, 1, "x")); a.Library.MarkActive(a.Days.Today);
        await Task.Delay(4000);
        Assert.True(a.Syncing.Waiting || cloud.Uploads > before);
    }

    [Fact]
    public async Task TwoDevicesWithNothingNewDoNotGoOnSending()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Connect(a); await Connect(b); await Pair(a, b, Number());
        await a.Syncing.Start(); await b.Syncing.Start();
        a.Library.SavePrepared(Ready(a, 1, "x")); b.Library.SavePrepared(Ready(b, 1, "y")); a.Save("find");
        await Task.Delay(9000);
        int before = cloud.Uploads, asked = cloud.Asked.Count;
        await Task.Delay(5000);
        Assert.Equal((before, asked), (cloud.Uploads, cloud.Asked.Count));
        Assert.False(a.Syncing.Waiting || b.Syncing.Waiting);
        Assert.Equal("find", b.Finds);
        Assert.Equal(a.Library.Prepared!.Day.Picks[0].Id, b.Library.Prepared!.Day.Picks[0].Id);
    }

    [Fact]
    public async Task WhatCameOverWifiGoesToDropboxSoon()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number()); await Connect(b); await b.Syncing.Start();
        int before = cloud.Uploads;
        a.Save("from phone"); await a.Syncing.Now(false);
        await Until(() => b.Finds == "from phone");
        await Task.Delay(4000);
        Assert.True(b.Syncing.Waiting || cloud.Uploads > before);
    }

    [Fact]
    public async Task AWrongClockDoesNotStopTomorrowsPicksForGood()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("Wrong clock"));
        await Connect(a); await Connect(b); await Connect(d);
        d.Library.SavePrepared(Ready(d, 400, "far")); await d.Syncing.Now(false);
        d.Library.SavePrepared(null); await d.Syncing.Now(false);
        a.Library.SavePrepared(Ready(a, 1, "next")); await a.Syncing.Now(false); await b.Syncing.Now(false);
        Assert.Equal("next", b.Library.Prepared?.Day.Picks[0].Id);
    }

    [Fact]
    public async Task AChangeWaitsUntilItIsReallySent()
    {
        var a = Make("A"); await Connect(a); await a.Syncing.Start();
        a.Save("new"); Assert.True(a.Syncing.Waiting);
        cloud.Hold = new();
        var now = a.Syncing.Now(false);
        await Task.Delay(300);
        bool waiting = a.Syncing.Waiting;
        cloud.Hold.SetResult(); cloud.Hold = null; await now;
        Assert.True(waiting);
    }

    [Fact]
    public async Task AChangeAlsoWaitsWhileItIsSentOverWifi()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number()); await a.Syncing.Start(); await a.Syncing.Now(true);
        // Something is open here, so it takes a while.
        Volatile.Write(ref a.Busy, true);
        a.Save("new");
        var now = a.Syncing.Now(false);
        await Task.Delay(300);
        bool waiting = a.Syncing.Waiting;
        Volatile.Write(ref a.Busy, false); await now;
        Assert.True(waiting);
        Assert.False(a.Syncing.Waiting);
    }

    [Fact]
    public async Task GoogleThatNoLongerLetsItInDoesNotHoldUpClosing()
    {
        var a = Make("A"); await ConnectGoogle(a); a.Restart(); google.Ended = true; await a.Syncing.Start();
        a.Save("new"); await a.Syncing.Now(false);
        Assert.Contains("no longer lets", a.Syncing.GoogleProblem);
        Assert.False(a.Syncing.Waiting);
    }

    [Fact]
    public async Task AChangeStillWaitsAfterAFailedSync()
    {
        var a = Make("A"); await Connect(a); await a.Syncing.Start();
        a.Save("new"); cloud.Offline = true; await a.Syncing.Now(false);
        Assert.True(a.Syncing.Waiting);
    }

    [Fact]
    public async Task ShowingAgainKeepsThePort()
    {
        var a = Make("A");
        for (int turn = 0; turn < 40; turn++)
        {
            using var stop = new CancellationTokenSource();
            var show = a.Syncing.Wifi.Show(Number(), stop.Token);
            Assert.Equal(ports[0], a.Syncing.Wifi.Port);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => show);
        }
    }

    [Fact]
    public async Task ALostLogIsMended()
    {
        var a = Make("A"); a.Save("a"); await Connect(a);
        File.WriteAllText(a.Folder.File("Sync.json"), "broken");
        a.Restart(); await a.Syncing.Now(false); await a.Syncing.Now(false);
        Assert.Null(a.Syncing.DropboxProblem);
    }

    [Fact]
    public async Task DropboxIsAskedAtOnceWhileADeviceIsOff()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(b, a, Number()); await Connect(a);
        b.Syncing.Dispose(); a.Restart(); cloud.Asked.Clear();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var start = a.Syncing.Start();
        while (cloud.Asked.IsEmpty) await Task.Delay(20);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"It took {watch.Elapsed.TotalSeconds:F1} s.");
        await start;
    }

    [Fact]
    public async Task BeingForgottenOnTheOtherSideIsExplained()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        await Pair(a, b, Number()); await Pair(a, d, Number());
        await a.Syncing.Forget(b.Vault.Ways.Id, default);
        await b.Syncing.Now(true);
        Assert.Contains("did not let this device in", b.Syncing.WifiProblem);
    }

    [Fact]
    public async Task CancelStopsAPairingHalfway()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        await Pair(a, b, Number());
        using var stop = new CancellationTokenSource();
        string number = Number();
        var show = a.Syncing.Wifi.Show(number, stop.Token);
        // This holds the pairing halfway.
        a.Busy = true;
        var join = d.Syncing.Wifi.Join(number, default);
        await Task.Delay(1500); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => show);
        Volatile.Write(ref a.Busy, false);
        // The other one may have been a moment ahead. It is told at its next sync.
        await Record.ExceptionAsync(() => join);
        await Task.Delay(800);
        Assert.Single(a.Syncing.Peers);
    }
}
