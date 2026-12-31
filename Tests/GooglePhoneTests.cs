namespace DailyFinds;

/// <summary>Google on an Android phone, where Google's own part signs in and hands over a pass each time.</summary>
public class GooglePhoneTests : SyncDevices
{
    private static Task Join(Device device) => device.Syncing.ConnectGoogle(page => Assert.Fail("A phone does not need the browser."), default);

    [Fact]
    public async Task APhoneAndAComputerKeepTheSame()
    {
        var part = new PretendPhone();
        var (phone, computer) = (Make("Phone", phone: part), Make("Computer"));
        phone.Save("a"); computer.Save("b");
        await ConnectGoogle(computer); await Join(phone); await computer.Syncing.Now(false);
        Assert.Equal(("a b", "a b"), (phone.Finds, computer.Finds));
        // Only pressing the button may put something on the screen.
        Assert.Equal(1, part.Said.Count(said => said == "ask"));
        phone.Restart();
        Assert.True(phone.Syncing.Google.Connected);
        computer.Save("d"); await computer.Syncing.Now(false); await phone.Syncing.Now(false);
        Assert.Equal("a b d", phone.Finds);
        Assert.Null(phone.Syncing.GoogleProblem);
        Assert.Equal(1, part.Said.Count(said => said == "ask"));
    }

    [Fact]
    public async Task SayingNoConnectsNothing()
    {
        var phone = Make("Phone", phone: new PretendPhone { SaysNo = true });
        Assert.Contains("not allowed", (await Assert.ThrowsAsync<GoogleException>(() => Join(phone))).Message);
        Assert.False(phone.Syncing.Any);
    }

    [Fact]
    public async Task WithoutTheFolderNothingIsConnected()
    {
        var phone = Make("Phone", phone: new PretendPhone { Unticked = true });
        Assert.Contains("its own folder", (await Assert.ThrowsAsync<GoogleException>(() => Join(phone))).Message);
        Assert.False(phone.Syncing.Any);
    }

    [Fact]
    public async Task WhenThePermissionIsTakenAwayItSaysSoAndAsksNothing()
    {
        var part = new PretendPhone();
        var phone = Make("Phone", phone: part);
        await Join(phone);
        phone.Restart();
        part.Allowed = false; part.Said.Clear();
        phone.Save("a"); await phone.Syncing.Now(false);
        Assert.Contains("no longer lets this device in", phone.Syncing.GoogleProblem);
        Assert.DoesNotContain("ask", part.Said);
    }

    [Fact]
    public async Task APassThatGoogleRefusesIsThrownAway()
    {
        var part = new PretendPhone();
        var phone = Make("Phone", phone: part);
        await Join(phone);
        phone.Restart();
        part.Pass = "old";
        phone.Save("a"); await phone.Syncing.Now(false);
        Assert.Contains("refused old", part.Said);
        Assert.Contains("try again", phone.Syncing.GoogleProblem);
        await phone.Syncing.Now(false);
        Assert.Null(phone.Syncing.GoogleProblem);
    }

    [Fact]
    public async Task AnOldPassDoesNotStopConnecting()
    {
        // The phone can still have one from before the permission was taken away and given again.
        var part = new PretendPhone { Pass = "old" };
        var phone = Make("Phone", phone: part);
        await Join(phone);
        Assert.True(phone.Syncing.Google.Connected);
        Assert.Equal(["ask", "refused old", "quiet"], part.Said);
    }

    [Theory]
    [InlineData(true, "internet connection")]
    [InlineData(false, "on this phone")]
    public async Task WhatGoesWrongInGooglesPartIsSaidInWords(bool offline, string said)
    {
        var part = new PretendPhone { Fails = new GooglePhoneException(offline, "code 7") };
        var phone = Make("Phone", phone: part);
        Assert.Contains(said, (await Assert.ThrowsAsync<GoogleException>(() => Join(phone))).Message);
        Assert.False(phone.Syncing.Any);
    }

    [Fact]
    public async Task APhoneWithoutGoogleIsNotOfferedItButCanStop()
    {
        var part = new PretendPhone();
        var phone = Make("Phone", phone: part);
        await Join(phone);
        part.Lost = true;
        Assert.False(phone.Syncing.Google.Available);
        var page = new SyncPage(phone.Syncing, TimeProvider.System);
        Assert.True(page.HasGoogle);
        await page.Stop(SyncWay.Google);
        Assert.False(page.HasGoogle);
    }

    [Fact]
    public void ThePhonesWordsDoNotSendAnyoneToTheBrowser()
    {
        Assert.DoesNotContain("browser", SyncPage.GoogleHowOnPhone + SyncPage.GoogleOpensOnPhone, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Open Google", SyncPage.GoogleHowOnPhone);
    }
}
