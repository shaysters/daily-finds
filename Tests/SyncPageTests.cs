using System.Security.Cryptography;
using System.Text;

namespace DailyFinds;

/// <summary>The page for syncing as every app shows it, and what phones need: sleeping, waking, and Google without a secret.</summary>
public sealed class SyncPageTests : SyncDevices
{
    [Fact]
    public async Task ACodeIsMadeShownChangedAndStopped()
    {
        Device one = Make("One"), two = Make("Two");
        SyncPage page = Page(one), other = Page(two);
        Assert.Equal(("Not connected.", "Make a code...", false, null), (page.Line(SyncWay.Code), SyncPage.Plain(page.CodeButton), page.CanChangeCode, page.CodeText));
        await page.MakeCode();
        Assert.Equal(("Show my code...", true), (SyncPage.Plain(page.CodeButton), page.CanChangeCode));
        Assert.StartsWith("Connected, synced at ", page.Line(SyncWay.Code));
        // Each digit is said, and what is shown can be typed or pasted as it is.
        Assert.Matches(@"^\d( \d){4}(, \d( \d){4}){5}$", page.CodeText);
        await two.Syncing.TypeCode(page.CodeText!, default);
        Assert.Equal(page.CodeToCopy, other.CodeToCopy);
        Assert.Equal("Synced with your sync code.", await page.SyncNow());
        service.Stop = "POST replaced";
        Assert.Contains("could not be stopped yet", await page.ChangeCode());
        Assert.Contains("could not be stopped yet", page.CodeShownHow);
        service.Stop = null;
        Assert.DoesNotContain("could not", await page.ChangeCode());
        Assert.DoesNotContain("could not", page.CodeShownHow);
        Assert.Equal("The code was changed on another device. Type the new code here.", await other.SyncNow());
        Assert.False(other.CanChangeCode);
        Assert.Equal("Your sync code is disconnected.", await other.DisconnectCode(false));
        Assert.Equal("Your sync code is disconnected, and the copy is deleted.", await page.DisconnectCode(true));
        Assert.Null(page.CodeText);
    }

    [Fact]
    public void ThePrivacyPolicyIsEasyToFind()
    {
        Assert.Equal("https://shaysters.github.io/daily-finds/privacy.html", AppInfo.Privacy.AbsoluteUri);
        Assert.Equal("Opened the privacy policy in your browser.", SyncPage.ReadPrivacy(_ => true));
        // Without a browser, the address can still be read or typed somewhere else.
        Assert.EndsWith(AppInfo.Privacy.AbsoluteUri, SyncPage.ReadPrivacy(_ => false));
        // Before Google is asked, on every device.
        foreach (string how in new[] { SyncPage.GoogleHow, SyncPage.GoogleHowOnPhone })
        {
            Assert.Contains("privacy policy", how);
            Assert.Contains("finds, picks and music choices", how);
        }
    }

    [Fact]
    public void SetupOffersACodeOnlyWhenThereIsAService()
    {
        Assert.Equal([SyncWay.Google, SyncWay.Dropbox, SyncWay.Code, SyncWay.Wifi], SyncPage.SetupWays(google: true, code: true).Select(row => row.Way));
        Assert.Equal([SyncWay.Dropbox, SyncWay.Wifi], SyncPage.SetupWays(google: false).Select(row => row.Way));
        Assert.Equal(Environment.GetEnvironmentVariable("DAILYFINDS_SERVICE") ?? "https://dailyfinds.shaysters.workers.dev/", CodeSync.Service.AbsoluteUri);
    }

    private SyncPage Page(Device device) => new(device.Syncing, clock);

    [Fact]
    public async Task DevicesAreListedAndCanBeDisconnected()
    {
        Device one = Make("One"), two = Make("Two");
        var page = Page(one);
        Assert.Empty(page.Devices);
        Assert.False(page.CanSync);
        await Pair(one, two, Number());
        var row = Assert.Single(page.Devices);
        Assert.StartsWith("Two, synced at ", row.Text);
        Assert.True(page.CanSync);
        Assert.Equal("Stop syncing with Two? Everything stays on both devices.", SyncPage.AskForget(row.Peer));
        Assert.Equal("Two is disconnected.", await page.Forget(row.Peer));
        Assert.Empty(page.Devices);
    }

    [Fact]
    public async Task EachCloudSaysHowItIs()
    {
        var one = Make("One");
        var page = Page(one);
        foreach (var way in new[] { SyncWay.Dropbox, SyncWay.Google })
        {
            Assert.False(page.Connected(way));
            Assert.Equal("Not connected.", page.Line(way));
            Assert.StartsWith("Connect ", SyncPage.Plain(page.Button(way)));
        }
        await Connect(one);
        await ConnectGoogle(one);
        foreach (var way in new[] { SyncWay.Dropbox, SyncWay.Google })
        {
            Assert.True(page.Connected(way));
            Assert.StartsWith("Connected, synced at ", page.Line(way));
            Assert.StartsWith("Disconnect ", SyncPage.Plain(page.Button(way)));
        }
        Assert.Equal("Synced with Dropbox. Synced with Google.", await page.SyncNow());
        cloud.Offline = true;
        Assert.Equal("Dropbox could not be reached. Check your internet connection. Synced with Google.", await page.SyncNow());
        cloud.Offline = false;
        Assert.Equal("Dropbox is disconnected.", await page.Stop(SyncWay.Dropbox));
        Assert.Equal("Google is disconnected.", await page.Stop(SyncWay.Google));
        Assert.Equal("Not connected.", page.Line(SyncWay.Google));
    }

    [Fact]
    public async Task AWrongNumberBringsANewOne()
    {
        Device one = Make("One"), two = Make("Two");
        var shown = new List<string>();
        string? said = null;
        var showing = SyncPage.ShowNumber(one.Syncing, (number, text) => { shown.Add(number); said = text; }, default);
        await Assert.ThrowsAnyAsync<Exception>(() => two.Syncing.Wifi.Join(shown[0].Replace(" ", "") == "111111" ? "222222" : "111111", default));
        await Until(() => shown.Count == 2);
        Assert.Matches("^([0-9] ){5}[0-9]$", shown[1]);
        Assert.Equal($"That did not work. The new number is {shown[1]}.", said);
        await two.Syncing.Wifi.Join(shown[1].Replace(" ", ""), default);
        Assert.Equal("Two", (await showing)!.Name);
    }

    [Fact]
    public async Task ShowingANumberCanBeStopped()
    {
        using var stop = new CancellationTokenSource();
        var showing = SyncPage.ShowNumber(Make("One").Syncing, (_, _) => { }, stop.Token);
        stop.Cancel();
        Assert.Null(await showing);
    }

    // ---- Phones ----

    [Fact]
    public async Task ASleepingPhoneIsNotThereUntilItWakes()
    {
        Device phone = Make("Phone"), other = Make("Other");
        await Pair(phone, other, Number());
        await phone.Syncing.Start();
        phone.Syncing.Sleep();
        other.Save("a");
        await other.Syncing.Now(false);
        Assert.Equal("", phone.Finds);
        // It can still sync by itself, and is gone again after that.
        await phone.Syncing.Now(false);
        Assert.Equal("a", phone.Finds);
        other.Save("b");
        await other.Syncing.Now(false);
        Assert.Equal("a", phone.Finds);
        await phone.Syncing.Wake();
        await other.Syncing.Now(false);
        await Until(() => phone.Finds == "a b");
    }

    [Fact]
    public async Task APhoneThatIsLeftWhileItConnectsIsNotThereAfterwards()
    {
        Device phone = Make("Phone"), other = Make("Other");
        await phone.Syncing.Start();
        string number = Number();
        var showing = other.Syncing.Wifi.Show(number, default);
        phone.Syncing.Sleep();
        await phone.Syncing.Wifi.Join(number, default);
        await showing;
        Assert.False(phone.Syncing.Wifi.Listening);
        other.Save("a");
        await other.Syncing.Now(false);
        Assert.Equal("", phone.Finds);
        await phone.Syncing.Wake();
        await other.Syncing.Now(false);
        await Until(() => phone.Finds == "a");
    }

    [Fact]
    public void WhatWasTickedInSetupIsStillKnownAfterTheAppWasEnded()
    {
        Device phone = Make("Phone");
        Assert.Empty(phone.Syncing.Planned);
        phone.Syncing.Plan([SyncWay.Dropbox, SyncWay.Wifi]);
        phone.Restart();
        Assert.Equal([SyncWay.Dropbox, SyncWay.Wifi], phone.Syncing.Planned);
        // Nothing is connected by that alone.
        Assert.False(phone.Syncing.Any);
        phone.Syncing.Plan([]);
        phone.Restart();
        Assert.Empty(phone.Syncing.Planned);
    }

    [Fact]
    public async Task ANumberStillWorksAfterSleeping()
    {
        Device phone = Make("Phone"), other = Make("Other");
        await phone.Syncing.Start();
        string number = Number();
        var showing = phone.Syncing.Wifi.Show(number, default);
        phone.Syncing.Sleep();
        await phone.Syncing.Wake();
        await other.Syncing.Wifi.Join(number, default);
        Assert.Equal("Other", (await showing).Name);
    }

    [Fact]
    public async Task OthersAreAskedBeforeNewPicksAreLookedFor()
    {
        Device one = Make("One"), two = Make("Two");
        await ConnectGoogle(one);
        await ConnectGoogle(two);
        one.Save("a");
        await one.Syncing.Now(false);
        await two.Syncing.Before(missing: true);
        Assert.Equal("a", two.Finds);
        one.Save("b");
        await one.Syncing.Now(false);
        // Nothing is missing, so nothing waits.
        await two.Syncing.Before(missing: false);
        Assert.Equal("a", two.Finds);
        await two.Syncing.Before(missing: true);
        Assert.Equal("a b", two.Finds);
    }

    [Fact]
    public async Task WorkWaitsUntilNothingElseIsOpen()
    {
        bool free = false;
        int done = 0;
        using var turns = new WindowTurns(work => work(), () => Volatile.Read(ref free));
        await turns.Run(() => done++, whenFree: false);
        Assert.Equal(1, done);
        var waiting = turns.Run(() => done++, whenFree: true);
        await Task.Delay(100);
        Assert.Equal(1, done);
        Volatile.Write(ref free, true);
        await waiting;
        Assert.Equal(2, done);
        await Assert.ThrowsAsync<IOException>(() => turns.Run(() => throw new IOException(), whenFree: false));
        turns.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turns.Run(() => done++, whenFree: false));
    }

    // ---- Google in an app that comes back by its own kind of address ----

    [Fact]
    public async Task GoogleComesBackToTheAppWithoutASecret()
    {
        var phone = Make("Phone", new("123-abc.apps.googleusercontent.com"));
        Assert.Equal("com.googleusercontent.apps.123-abc", phone.Syncing.Google.Scheme);
        await phone.Syncing.ConnectGoogle(page =>
        {
            var asked = Asked(page);
            Assert.Equal(("123-abc.apps.googleusercontent.com", "com.googleusercontent.apps.123-abc:/signed-in"), (asked["client_id"], asked["redirect_uri"]));
            Assert.False(phone.Syncing.Google.Returned(new("com.googleusercontent.apps.123-abc:/signed-in?state=other&code=good")));
            Assert.True(phone.Syncing.Google.Returned(new($"com.googleusercontent.apps.123-abc:/signed-in?state={asked["state"]}&code=good&scope=x")));
        }, default);
        Assert.True(phone.Syncing.Google.Connected);
        // Too late, or from somewhere else.
        Assert.False(phone.Syncing.Google.Returned(new("com.googleusercontent.apps.123-abc:/signed-in?code=good")));
    }

    [Fact]
    public async Task SayingNoToGoogleConnectsNothing()
    {
        var phone = Make("Phone", new("123-abc.apps.googleusercontent.com"));
        var error = await Assert.ThrowsAsync<GoogleException>(() => phone.Syncing.ConnectGoogle(page => phone.Syncing.Google.Returned(null), default));
        Assert.Contains("not allowed", error.Message);
        Assert.False(phone.Syncing.Any);
    }

    [Fact]
    public void WithoutAnIdGoogleIsNotOffered()
    {
        Assert.Null(GoogleApp.Of(""));
        Assert.Equal("1.apps.googleusercontent.com", GoogleApp.Of("1.apps.googleusercontent.com")!.Id);
    }

    [Fact]
    public void AppleDevicesHaveAnIdOfTheirOwn()
    {
        var phone = Make("Phone", GoogleApp.Apple);
        Assert.True(phone.Syncing.Google.Available);
        Assert.Null(GoogleApp.Apple.Secret);
        // The id that Google gave out for io.github.shaysters.dailyfinds, and the kind of address that belongs to it.
        Assert.Equal("com.googleusercontent.apps.607984612134-orvnvnl7og47tebsvbqsdcjnpd6rosds", phone.Syncing.Google.Scheme);
    }

    // ---- The keys ----

    [Fact]
    public void KeysOpenOnlyOnTheSameMachine()
    {
        byte[] secret = Encoding.UTF8.GetBytes("a key");
        var here = new SyncLock("machine one");
        byte[] closed = here.Close(secret);
        Assert.NotEqual(closed, here.Close(secret));
        Assert.DoesNotContain("a key", Encoding.Latin1.GetString(closed));
        Assert.Equal(secret, new SyncLock("machine one").Open(closed));
        Assert.ThrowsAny<CryptographicException>(() => new SyncLock("machine two").Open(closed));
        Assert.ThrowsAny<CryptographicException>(() => here.Open([1, 2, 3]));
        closed[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => here.Open(closed));
    }
}
