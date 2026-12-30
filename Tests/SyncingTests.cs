using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DailyFinds;

public class SyncingTests : SyncDevices
{
    [Fact]
    public async Task TypingTheNumberConnectsAndSyncsAtOnce()
    {
        var (a, b) = (Make("Computer"), Make("Phone"));
        a.Library.SaveChoices(Choices.Default with { Popularity = Popularity.RadioHits });
        a.Save("a"); b.Save("b");
        await Pair(a, b, Number());
        Assert.Equal("a b", a.Finds);
        Assert.Equal("a b", b.Finds);
        Assert.Equal(Popularity.RadioHits, b.Library.Choices.Popularity);
        Assert.Equal("Phone", Assert.Single(a.Syncing.Peers).Name);
        Assert.Equal("Computer", Assert.Single(b.Syncing.Peers).Name);
    }

    [Fact]
    public async Task LaterTheyFindEachOtherAlsoAfterARestart()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number());
        a.Restart(); b.Restart();
        a.Save("late");
        a.Syncing.Wifi.Listen();
        Assert.Single(await b.Syncing.Wifi.SyncAll(false, default));
        Assert.Equal("late", b.Finds);
        Assert.NotNull(b.Syncing.Met(a.Vault.Ways.Id));
    }

    [Fact]
    public async Task AWrongNumberConnectsNothingAndLeavesSyncingOff()
    {
        var (a, b) = (Make("A"), Make("B"));
        var showing = a.Syncing.Wifi.Show("111111", default);
        string wrong = Number() is var number && number == "111111" ? "111112" : number;
        var error = await Assert.ThrowsAsync<SyncRefusedException>(() => b.Syncing.Wifi.Join(wrong, default));
        Assert.Contains("number was not right", Syncing.Explain(error));
        await Assert.ThrowsAsync<SyncRefusedException>(() => showing);
        Assert.False(a.Syncing.On || b.Syncing.On || a.Syncing.Any || b.Syncing.Any);
    }

    [Fact]
    public async Task WithNoNumberShowingNothingIsFound()
    {
        var b = Make("B");
        await Assert.ThrowsAsync<SyncNotFoundException>(() => b.Syncing.Wifi.Join(Number(), default));
        Assert.False(b.Syncing.On);
    }

    [Fact]
    public async Task TwoDevicesThatShowANumberAreNotMixedUp()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        using var stop = new CancellationTokenSource();
        var one = a.Syncing.Wifi.Show(Number(), stop.Token);
        var other = b.Syncing.Wifi.Show(Number(), stop.Token);
        var error = await Assert.ThrowsAsync<SyncNotFoundException>(() => d.Syncing.Wifi.Join(Number(), default));
        Assert.Contains("More than one", error.Message);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => one);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => other);
    }

    [Fact]
    public async Task ADisconnectedDeviceIsNoLongerLetIn()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number());
        await a.Syncing.Forget(b.Vault.Ways.Id, default);
        Assert.False(a.Syncing.On);
        a.Save("private");
        // It is still found, because it waits for another new device.
        using var stop = new CancellationTokenSource();
        var showing = a.Syncing.Wifi.Show(Number(), stop.Token);
        await Assert.ThrowsAsync<SyncNotFoundException>(() => b.Syncing.Wifi.SyncAll(true, default));
        Assert.Equal("", b.Finds);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => showing);
    }

    [Fact]
    public async Task StrangersAndJunkChangeNothing()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number());
        for (int turn = 0; turn < 12; turn++)
        {
            using var junk = new TcpClient();
            await junk.ConnectAsync(IPAddress.Loopback, ports[0]);
            await junk.GetStream().WriteAsync(new byte[turn * 40]);
        }
        a.Save("still works");
        await Until(() => { b.Syncing.Wifi.SyncAll(false, default).GetAwaiter().GetResult(); return b.Finds == "still works"; });
    }

    [Fact]
    public async Task ADeviceWithoutSyncingShowsTheNumberAndStillTakesTheChoicesOfTheOther()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("New"));
        a.Library.SaveChoices(Choices.Default with { Popularity = Popularity.RadioHits });
        await Pair(a, b, Number());
        d.Library.SaveChoices(Choices.Default with { Popularity = Popularity.HiddenGems });
        await Pair(d, b, Number());
        Assert.Equal(Popularity.RadioHits, d.Library.Choices.Popularity);
        Assert.Equal(Popularity.RadioHits, b.Library.Choices.Popularity);
    }

    [Fact]
    public async Task NothingIsTakenInWhileAWindowIsOpen()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number());
        b.Busy = true;
        a.Save("x");
        var sync = b.Syncing.Now(true);
        await Task.Delay(300);
        Assert.Equal("", b.Finds);
        Volatile.Write(ref b.Busy, false);
        await sync;
        Assert.Equal("x", b.Finds);
    }

    [Fact]
    public async Task AChangeIsSentByItself()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number());
        await a.Syncing.Start(); await b.Syncing.Start();
        a.Save("by itself");
        await Until(() => b.Finds == "by itself");
    }

    // ---- Dropbox ----

    [Fact]
    public async Task DropboxKeepsAllDevicesTheSame()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Library.SaveChoices(Choices.Default with { Popularity = Popularity.RadioHits });
        a.Save("a"); b.Save("b");
        await Connect(a); await Connect(b); await a.Syncing.Now(false);
        Assert.Equal("a b", a.Finds);
        Assert.Equal("a b", b.Finds);
        Assert.Equal(Popularity.RadioHits, b.Library.Choices.Popularity);
        b.Restart();
        Assert.True(b.Syncing.Dropbox.Connected);
        b.Library.SaveFinds([]); await b.Syncing.Now(false); await a.Syncing.Now(false);
        Assert.Equal("", a.Finds);
        Assert.Null(a.Syncing.DropboxProblem);
    }

    [Fact]
    public async Task DifferentPicksOfOneDayDoNotReplaceEachOtherForever()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Library.AddDay(Sample.Day(a.Days.Today.ToString("yyyy-MM-dd"), Sample.Pick(id: "one")));
        b.Library.AddDay(Sample.Day(b.Days.Today.ToString("yyyy-MM-dd"), Sample.Pick(id: "two"), Sample.Pick(PickKind.Artist, "x")));
        await Connect(a); await Connect(b); await a.Syncing.Now(false); await b.Syncing.Now(false);
        int before = cloud.Uploads;
        for (int turn = 0; turn < 3; turn++) { await a.Syncing.Now(false); await b.Syncing.Now(false); }
        Assert.Equal(before, cloud.Uploads);
        Assert.Equal(["one", "x"], a.Library.Day(a.Days.Today)!.Picks.Select(pick => pick.Id));
        Assert.Equal(["two", "x"], b.Library.Day(b.Days.Today)!.Picks.Select(pick => pick.Id));
    }

    [Fact]
    public async Task WhenTwoSaveAtOnceNothingIsLost()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Connect(a); await Connect(b); await a.Syncing.Now(false);
        a.Save("a"); b.Save("b");
        cloud.BeforeUpload = () => b.Syncing.Now(false).GetAwaiter().GetResult();
        await a.Syncing.Now(false); await b.Syncing.Now(false);
        Assert.Null(a.Syncing.DropboxProblem);
        Assert.Equal("a b", a.Finds);
        Assert.Equal("a b", b.Finds);
    }

    [Fact]
    public async Task ADamagedCopyIsLeftAloneAndExplained()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); await Connect(a);
        cloud.File = [1, 2, 3];
        await a.Syncing.Now(false);
        Assert.Contains("could not be read", a.Syncing.DropboxProblem);
        await Assert.ThrowsAsync<DropboxException>(() => Connect(b));
        Assert.Equal([1, 2, 3], cloud.File);
        Assert.False(b.Syncing.On || b.Syncing.Any);
        Assert.Equal("a", a.Finds);
    }

    [Fact]
    public async Task AWrongCodeOrNoInternetIsExplainedAndConnectsNothing()
    {
        var a = Make("A");
        a.Syncing.Dropbox.SignIn();
        Assert.Contains("did not accept", (await Assert.ThrowsAsync<DropboxException>(() => a.Syncing.ConnectDropbox("wrong", default))).Message);
        cloud.Offline = true;
        Assert.Contains("internet", Syncing.Explain(await Assert.ThrowsAsync<HttpRequestException>(() => a.Syncing.ConnectDropbox("good", default))));
        Assert.False(a.Syncing.On || a.Syncing.Any);
        cloud.Offline = false;
        await a.Syncing.ConnectDropbox("good", default);
        cloud.Offline = true; await a.Syncing.Now(false);
        Assert.Contains("internet", a.Syncing.DropboxProblem);
        cloud.Offline = false; await a.Syncing.Now(false);
        Assert.Null(a.Syncing.DropboxProblem);
    }

    [Fact]
    public async Task WhenDropboxLetsItInNoMoreTheUserIsTold()
    {
        var a = Make("A");
        a.Save("a"); await Connect(a); a.Restart();
        cloud.Ended = true; await a.Syncing.Now(false);
        Assert.Contains("connect it again", a.Syncing.DropboxProblem);
        await a.Syncing.DisconnectDropbox(default);
        Assert.False(a.Syncing.Any || a.Syncing.On);
        Assert.Equal("a", a.Finds);
    }

    // ---- More than one way at once ----

    [Fact]
    public async Task WhatComesInOneWayGoesOutTheOther()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        await Pair(a, b, Number());
        await Connect(b); await Connect(d);
        a.Save("from a"); d.Save("from d");
        await d.Syncing.Now(false); await b.Syncing.Now(false); await b.Syncing.Now(false); await d.Syncing.Now(false);
        Assert.Equal("from a from d", a.Finds);
        Assert.Equal("from a from d", d.Finds);
        // Turning one off leaves the other on.
        await b.Syncing.DisconnectDropbox(default);
        Assert.True(b.Syncing.On);
        a.Save("more"); await b.Syncing.Now(false);
        Assert.Contains("more", b.Finds);
    }

    [Fact]
    public async Task OneWayThatFailsDoesNotStopTheOther()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b, Number()); await Connect(b);
        cloud.Offline = true; a.Save("x");
        await b.Syncing.Now(false);
        Assert.Equal("x", b.Finds);
        Assert.NotNull(b.Syncing.DropboxProblem);
        Assert.Null(b.Syncing.WifiProblem);
    }

    [Fact]
    public async Task KeysAreLockedAndUnreadableOnesStartAsNew()
    {
        var a = Make("A");
        await Connect(a);
        string saved = File.ReadAllText(a.Folder.File("SyncKeys.json"));
        Assert.DoesNotContain("Dropbox", saved);
        var elsewhere = new SyncVault(a.Folder.Path, bytes => bytes, _ => throw new System.Security.Cryptography.CryptographicException());
        Assert.False(elsewhere.Ways.Any);
        Assert.NotEqual(a.Vault.Ways.Id, elsewhere.Ways.Id);
    }
}
