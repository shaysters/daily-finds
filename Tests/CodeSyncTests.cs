using System.Text;

namespace DailyFinds;

public class CodeSyncTests : SyncDevices
{
    private static async Task<string> Start(Device device) { await device.Syncing.MakeCode(default); return device.Syncing.Code.Text!; }
    private static Task Join(Device device, string code) => device.Syncing.TypeCode(code, default);
    private static Task<CodeException> Fails(Func<Task> work) => Assert.ThrowsAsync<CodeException>(work);

    [Fact]
    public async Task ACodeKeepsAllDevicesTheSame()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        a.Library.SaveChoices(Choices.Default with { Popularity = Popularity.RadioHits });
        a.Save("a"); b.Save("b"); d.Save("d");
        string code = await Start(a);
        Assert.Matches(@"^\d{5}( \d{5}){5}$", code);
        await Join(b, code); await Join(d, code.Replace(" ", "")); await a.Syncing.Now(true); await b.Syncing.Now(true);
        a.Save("late"); await a.Syncing.Now(true); await b.Syncing.Now(true);
        Assert.Equal(["a b d late", "a b d late"], new[] { a, b }.Select(device => device.Finds));
        // Whoever joins takes the choices of those who sync already.
        Assert.Equal(Popularity.RadioHits, b.Library.Choices.Popularity);
        b.Restart();
        Assert.Equal(code, b.Syncing.Code.Text);
        b.Library.SaveFinds([]); await b.Syncing.Now(true); await a.Syncing.Now(true);
        Assert.Equal("", a.Finds);
        Assert.Null(a.Syncing.CodeProblem);
    }

    [Fact]
    public async Task WhatIsSentCannotBeRead()
    {
        var a = Make("A");
        a.Library.Keep(Sample.Pick(title: "Very Secret Song"), a.Days.Today, "my secret note");
        string code = await Start(a);
        var sent = Assert.Single(service.Sent);
        foreach (string hidden in new[] { "Secret", "secret", code, code.Replace(" ", ""), "\u001f\u008b\u0008\u0000" }) Assert.DoesNotContain(hidden, Encoding.Latin1.GetString(sent), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWrongCodeIsFoundBeforeAnythingIsSent()
    {
        var a = Make("A");
        Assert.Contains("30 digits", (await Fails(() => Join(a, "12345"))).Message);
        string text = SyncCode.New().ToString();
        Assert.Contains("not right", (await Fails(() => Join(a, (text[0] == '1' ? '2' : '1') + text[1..]))).Message);
        Assert.Empty(service.Asked);
        Assert.Contains("nothing", (await Fails(() => Join(a, text))).Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(a.Syncing.Any);
        Assert.False(a.Syncing.On);
    }

    [Fact]
    public async Task WhenTwoSaveAtOnceNothingIsLost()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Join(b, await Start(a));
        a.Save("a"); b.Save("b");
        service.BeforeUpload = () => b.Syncing.Now(true).GetAwaiter().GetResult();
        await a.Syncing.Now(true); await b.Syncing.Now(true);
        Assert.Equal(("a b", "a b"), (a.Finds, b.Finds));
    }

    [Fact]
    public async Task ANewCodeStopsTheOldOneAndTheOthersAreTold()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        string old = await Start(a);
        await Join(b, old);
        b.Save("b"); await b.Syncing.Now(true);
        a.Save("a");
        await a.Syncing.ChangeCode(default);
        string fresh = a.Syncing.Code.Text!;
        Assert.NotEqual(old, fresh);
        Assert.Equal("a b", a.Finds);
        b.Save("later"); await b.Syncing.Now(true);
        Assert.True(b.Syncing.Code.Ended);
        Assert.Contains("changed on another device", b.Syncing.CodeProblem);
        Assert.Contains("changed", (await Fails(() => Join(d, old))).Message);
        await Join(b, fresh); await a.Syncing.Now(true);
        Assert.Equal(("a b later", "a b later"), (a.Finds, b.Finds));
        Assert.False(b.Syncing.Code.Ended);
    }

    [Fact]
    public async Task WhenTheNewCopyCannotBeMadeTheOldCodeGoesOn()
    {
        var (a, b) = (Make("A"), Make("B"));
        string old = await Start(a);
        service.Stop = "PUT";
        await Fails(() => a.Syncing.ChangeCode(default));
        service.Stop = null;
        Assert.Equal(old, a.Syncing.Code.Text);
        a.Save("a"); await a.Syncing.Now(true); await Join(b, old);
        Assert.Equal("a", b.Finds);
    }

    [Fact]
    public async Task WhenTheOldCodeCouldNotBeStoppedThatIsTriedAgain()
    {
        var (a, b) = (Make("A"), Make("B"));
        string old = await Start(a);
        service.Stop = "POST replaced";
        Assert.Equal(OldCode.Later, await a.Syncing.ChangeCode(default));
        Assert.NotEqual(old, a.Syncing.Code.Text);
        a.Restart();
        service.Stop = null;
        await a.Syncing.Now(true);
        Assert.Contains("changed", (await Fails(() => Join(b, old))).Message);
    }

    [Fact]
    public async Task AnOldCodeStaysStoppedAlsoWhenItsCopyWasDeletedFirst()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        string old = await Start(a);
        await Join(b, old); await Join(d, old);
        service.Stop = "POST replaced";
        Assert.Equal(OldCode.Later, await a.Syncing.ChangeCode(default));
        service.Stop = null;
        await b.Syncing.DisconnectCode(delete: true, default);
        await a.Syncing.Now(true);
        Assert.False(a.Syncing.Code.OldWorks);
        // This one still has the old code, and must not bring it back.
        d.Save("d"); await d.Syncing.Now(true);
        Assert.True(d.Syncing.Code.Ended);
        Assert.Contains("changed", (await Fails(() => Join(b, old))).Message);
        await Join(d, a.Syncing.Code.Text!); await a.Syncing.Now(true);
        Assert.Equal("d", a.Finds);
    }

    [Fact]
    public async Task ACopyThatIsGoneIsMadeAgain()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        string code = await Start(a);
        await Join(b, code);
        a.Save("a"); await a.Syncing.Now(true); await b.Syncing.Now(true);
        await a.Syncing.DisconnectCode(delete: true, default);
        Assert.False(a.Syncing.Any);
        Assert.Null(a.Syncing.Code.Text);
        await b.Syncing.Now(true);
        await Join(d, code);
        Assert.Equal("a", d.Finds);
    }

    [Fact]
    public async Task LeavingKeepsTheCopyForTheOthers()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a");
        string code = await Start(a);
        await a.Syncing.DisconnectCode(delete: false, default);
        await Join(b, code);
        Assert.Equal(("a", "a"), (a.Finds, b.Finds));
    }

    [Fact]
    public async Task WhenTheCopyCannotBeDeletedItStaysConnectedAndSaysSo()
    {
        var a = Make("A");
        await Start(a);
        service.Offline = true;
        Assert.Contains("internet", (await Fails(() => a.Syncing.DisconnectCode(delete: true, default))).Message);
        Assert.NotNull(a.Syncing.Code.Text);
    }

    [Fact]
    public async Task NothingIsSentOrFetchedWhenNothingChanged()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Join(b, await Start(a)); await a.Syncing.Now(true); await b.Syncing.Now(true);
        int sent = service.Sent.Count;
        for (int turn = 0; turn < 3; turn++) { await a.Syncing.Now(true); await b.Syncing.Now(true); }
        Assert.Equal(sent, service.Sent.Count);
    }

    [Fact]
    public async Task TheServiceIsNotAskedEveryFiveMinutes()
    {
        var a = Make("A");
        await Start(a); await a.Syncing.Start();
        int asked = service.Asked.Count;
        clock.By += TimeSpan.FromMinutes(5); await a.Syncing.Now(false);
        clock.By += TimeSpan.FromMinutes(5); await a.Syncing.Now(false);
        Assert.Equal(asked, service.Asked.Count);
        clock.By += TimeSpan.FromMinutes(5); await a.Syncing.Now(false);
        Assert.Equal(asked + 1, service.Asked.Count);
        // Coming back and changing something do not wait for that.
        clock.By += TimeSpan.FromMinutes(1); await a.Syncing.Wake();
        Assert.Equal(asked + 2, service.Asked.Count);
        a.Save("a"); await a.Syncing.Now(false);
        Assert.True(service.Asked.Count > asked + 2);
    }

    [Fact]
    public async Task ABusyServiceOrNoInternetIsSaidAndLosesNothing()
    {
        var (a, b) = (Make("A"), Make("B"));
        string code = await Start(a);
        a.Save("a");
        service.Busy = true; await a.Syncing.Now(true);
        Assert.Contains("busy", a.Syncing.CodeProblem);
        (service.Busy, service.Offline) = (false, true); await a.Syncing.Now(true);
        Assert.Contains("internet", a.Syncing.CodeProblem);
        service.Offline = false; await a.Syncing.Now(true);
        Assert.Null(a.Syncing.CodeProblem);
        await Join(b, code);
        Assert.Equal("a", b.Finds);
    }

    [Fact]
    public async Task AnAnswerThatGotLostDoesNotLoseAnything()
    {
        var (a, b) = (Make("A"), Make("B"));
        string code = await Start(a);
        a.Save("a"); service.LoseAnswer = true;
        await a.Syncing.Now(true); await a.Syncing.Now(true);
        Assert.Null(a.Syncing.CodeProblem);
        await Join(b, code);
        Assert.Equal("a", b.Finds);
    }

    [Fact]
    public async Task ACodeGoesTogetherWithGoogle()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        await ConnectGoogle(a); await Join(b, await Start(a)); await ConnectGoogle(d);
        d.Save("d"); await d.Syncing.Now(true); await a.Syncing.Now(true); await a.Syncing.Now(true); await b.Syncing.Now(true);
        Assert.Equal("d", b.Finds);
    }

    [Fact]
    public async Task ATypedCodeTakesThePlaceOfTheOneThatWasThere()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); b.Save("b");
        string one = await Start(a);
        await Start(b); await Join(b, one); await a.Syncing.Now(true);
        Assert.Equal(("a b", "a b", one), (a.Finds, b.Finds, b.Syncing.Code.Text));
    }

    [Fact]
    public async Task AnOldCodeIsAlsoStoppedAfterDisconnecting()
    {
        var (a, b) = (Make("A"), Make("B"));
        string old = await Start(a);
        service.Stop = "POST replaced";
        Assert.Equal(OldCode.Later, await a.Syncing.ChangeCode(default));
        await a.Syncing.DisconnectCode(delete: false, default);
        a.Restart();
        service.Stop = null;
        await a.Syncing.Start();
        await Until(() => a.Vault.Ways.OldCodes == null);
        Assert.Contains("changed", (await Fails(() => Join(b, old))).Message);
        // It is not syncing with anything because of that.
        Assert.False(a.Syncing.Any);
    }

    [Fact]
    public async Task AnOldCodeThatIsTypedAgainIsNotStopped()
    {
        var a = Make("A");
        string old = await Start(a);
        service.Stop = "POST replaced";
        await a.Syncing.ChangeCode(default);
        await Join(a, old);
        service.Stop = null;
        await a.Syncing.Now(true); await a.Syncing.Now(true);
        Assert.Null(a.Syncing.CodeProblem);
        Assert.Equal(old, a.Syncing.Code.Text);
    }

    [Fact]
    public async Task WhenTooMuchIsSavedThatIsSaidOnceAndNotSentAgainAndAgain()
    {
        var a = Make("A");
        await Start(a); await a.Syncing.Start();
        service.Most = 100;
        a.Save("a"); await a.Syncing.Now(true);
        Assert.Contains("more than fits", a.Syncing.CodeProblem);
        Assert.False(a.Syncing.Waiting);
        int sent = service.Sent.Count;
        clock.By += TimeSpan.FromMinutes(5); await a.Syncing.Now(false);
        Assert.Equal(sent, service.Sent.Count);
    }

    [Fact]
    public async Task ACloudThatNoLongerWorksDoesNotMakeTheCodeAskMore()
    {
        var a = Make("A");
        await Connect(a); await Start(a); await a.Syncing.Start();
        cloud.Offline = true;
        a.Save("a"); await a.Syncing.Now(false);
        Assert.True(a.Syncing.Waiting);
        int asked = service.Asked.Count;
        clock.By += TimeSpan.FromMinutes(5); await a.Syncing.Now(false);
        Assert.Equal(asked, service.Asked.Count);
    }

    [Fact]
    public async Task ACodeThatWasStoppedIsNotAskedForAnyMore()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Join(b, await Start(a));
        await a.Syncing.ChangeCode(default);
        await b.Syncing.Now(true);
        b.Restart();
        Assert.True(b.Syncing.Code.Ended);
        int asked = service.Asked.Count;
        await b.Syncing.Now(true);
        Assert.Equal(asked, service.Asked.Count);
        Assert.Contains("changed on another device", b.Syncing.CodeProblem);
        Assert.False(b.Syncing.Waiting);
    }

    [Fact]
    public async Task WhenThingsCameInItIsConnectedAlsoWhenSendingDidNotWork()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); b.Save("b");
        string code = await Start(a);
        await b.Syncing.Start();
        service.Stop = "PUT";
        await Join(b, code);
        Assert.Equal(("a b", code), (b.Finds, b.Syncing.Code.Text));
        Assert.True(b.Syncing.Waiting);
        service.Stop = null;
        await b.Syncing.Now(false); await a.Syncing.Now(true);
        Assert.Equal("a b", a.Finds);
        Assert.False(b.Syncing.Waiting);
    }

    [Fact]
    public async Task WhenAnotherDeviceChangedTheCodeAtTheSameTimeThatIsSaid()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Join(b, await Start(a));
        var page = new SyncPage(a.Syncing, clock);
        service.BeforeReplace = () => b.Syncing.ChangeCode(default).GetAwaiter().GetResult();
        Assert.Contains("another device made a new code at the same time", await page.ChangeCode(), StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(a.Syncing.Code.Text, b.Syncing.Code.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoppingWhileACodeIsConnectedLeavesEverythingAsItWas(bool hadOne)
    {
        var (a, b) = (Make("A"), Make("B"));
        b.Save("b");
        string code = await Start(a);
        string? before = hadOne ? await Start(b) : null;
        using var stop = new CancellationTokenSource();
        service.BeforeUpload = stop.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b.Syncing.TypeCode(code, stop.Token));
        Assert.Equal((before, hadOne, hadOne), (b.Syncing.Code.Text, b.Syncing.Any, b.Syncing.On));
    }

    [Fact]
    public async Task ADeviceWhoseCodeWasChangedNeverSaysThatAllIsWell()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Join(b, await Start(a));
        await a.Syncing.ChangeCode(default);
        var page = new SyncPage(b.Syncing, clock);
        bool told = false;
        b.Syncing.Told += () => told = true;
        await Fails(page.ChangeCode);
        Assert.True(told);
        Assert.Contains("changed on another device", page.Line(SyncWay.Code));
        Assert.StartsWith("This code no longer works", page.CodeShownHow);
        Assert.DoesNotContain("30 digits", page.CodeShownHow);
    }

    [Fact]
    public async Task WhatCouldNotBeSentYetIsSaidWhenConnecting()
    {
        var (a, b) = (Make("A"), Make("B"));
        b.Save("b");
        string code = await Start(a);
        var page = new SyncPage(b.Syncing, clock);
        service.Most = 100;
        await Join(b, code);
        Assert.Contains("more than fits", page.JoinedCode);
        Assert.DoesNotContain("and synced", page.JoinedCode);
        Assert.Contains("more than fits", page.Line(SyncWay.Code));
        service.Most = 7_000_000;
        await b.Syncing.Now(true);
        Assert.Equal("Your sync code is connected, and synced.", page.JoinedCode);
    }

    [Fact]
    public async Task ALostAnswerAboutTheOldCodeIsNotAnotherDevice()
    {
        var a = Make("A");
        await Start(a);
        service.LoseReplaced = true;
        Assert.Equal(OldCode.Later, await a.Syncing.ChangeCode(default));
        Assert.Equal(OldCode.Stopped, await a.Syncing.ChangeCode(default));
    }

    [Fact]
    public async Task AWayThatWasJustConnectedHasNothingWaiting()
    {
        var (a, b) = (Make("A"), Make("B"));
        await Pair(a, b); await a.Syncing.Start();
        a.Save("a"); await a.Syncing.Now(true);
        Assert.False(a.Syncing.Waiting);
        await Connect(a); Assert.False(a.Syncing.Waiting);
        await ConnectGoogle(a); Assert.False(a.Syncing.Waiting);
        await Start(a); Assert.False(a.Syncing.Waiting);
    }

    [Fact]
    public async Task ItOnlyPromisesToTryAgainWhenItDoes()
    {
        var a = Make("A");
        service.Busy = true;
        string said = Syncing.Explain(await Fails(() => Start(a)));
        Assert.Contains("busy", said);
        Assert.DoesNotContain("will try", said);
        service.Busy = false;
        await Start(a);
        service.Busy = true; await a.Syncing.Now(true);
        Assert.Contains("Daily Finds will try again", a.Syncing.CodeProblem);
    }

    [Fact]
    public async Task DisconnectingSaysWhenAnOldCodeStillWorks()
    {
        var a = Make("A");
        await Start(a);
        service.Stop = "POST replaced";
        await a.Syncing.ChangeCode(default);
        Assert.Contains("old code could not be stopped", await new SyncPage(a.Syncing, clock).DisconnectCode(true));
    }

    [Fact]
    public async Task ADamagedCopyIsNotFetchedAgainAndAgain()
    {
        var (a, b) = (Make("A"), Make("B"));
        string code = await Start(a); await a.Syncing.Start();
        service.Damage();
        a.Restart(); await a.Syncing.Start();
        a.Save("a"); await a.Syncing.Now(false);
        Assert.False(a.Syncing.Waiting);
        // The button for a new code is not there on a device that is not connected.
        Assert.Contains("on the device that has it", Syncing.Explain(await Assert.ThrowsAnyAsync<Exception>(() => Join(b, code))));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("http://127.0.0.1:8797/", true)]
    [InlineData("https://dailyfinds.shaysters.workers.dev/", true)]
    [InlineData("http://dailyfinds.shaysters.workers.dev/", false)]
    [InlineData("https://somewhere.example/", false)]
    public void OnlyOurOwnServiceCanBeTried(string? address, bool works) => Assert.Equal(works, CodeSync.Trying(address) != null);

    [Fact]
    public void WithoutAServiceCodesAreNotOffered()
    {
        var a = Make("A");
        Assert.True(a.Syncing.Code.Available);
        using var without = new CodeSync(a.Vault, a.Syncing, null);
        Assert.False(without.Available);
    }
}
