namespace DailyFinds;

public class GoogleSyncTests : SyncDevices
{
    [Fact]
    public async Task GoogleKeepsAllDevicesTheSame()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        a.Library.SaveChoices(Choices.Default with { Popularity = Popularity.RadioHits });
        a.Save("a"); b.Save("b"); d.Save("d");
        await ConnectGoogle(a); await ConnectGoogle(b); await ConnectGoogle(d); await a.Syncing.Now(false); await b.Syncing.Now(false);
        Assert.Equal(["a b d", "a b d", "a b d"], new[] { a, b, d }.Select(device => device.Finds));
        Assert.Equal(Popularity.RadioHits, b.Library.Choices.Popularity);
        b.Restart();
        Assert.True(b.Syncing.Google.Connected);
        b.Library.SaveFinds([]); await b.Syncing.Now(false); await a.Syncing.Now(false);
        Assert.Equal("", a.Finds);
        Assert.Null(a.Syncing.GoogleProblem);
        Assert.Equal(3, google.Files.Count);
    }

    [Fact]
    public async Task ComingBackToTheAppFetchesWhatIsNewButNotAllTheTime()
    {
        var (a, b) = (Make("A"), Make("B"));
        await ConnectGoogle(a); await ConnectGoogle(b);
        a.Save("new"); await a.Syncing.Now(false);
        await b.Syncing.Wake();
        Assert.Equal("", b.Finds);
        await b.Syncing.Start();
        Assert.Equal("new", b.Finds);
        a.Save("newer"); await a.Syncing.Now(false);
        await b.Syncing.Wake();
        Assert.Equal("new", b.Finds);
        clock.By += TimeSpan.FromSeconds(31);
        await b.Syncing.Wake();
        Assert.Equal("new newer", b.Finds);
    }

    [Fact]
    public async Task WhenNothingChangedNothingIsSentOrFetched()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Library.AddDay(Sample.Day(a.Days.Today.ToString("yyyy-MM-dd"), Sample.Pick(id: "one")));
        b.Library.AddDay(Sample.Day(b.Days.Today.ToString("yyyy-MM-dd"), Sample.Pick(id: "two")));
        await ConnectGoogle(a); await ConnectGoogle(b);
        for (int turn = 0; turn < 2; turn++) { await a.Syncing.Now(false); await b.Syncing.Now(false); }
        var before = (google.Uploads, google.Downloads);
        for (int turn = 0; turn < 3; turn++) { await a.Syncing.Now(false); await b.Syncing.Now(false); }
        Assert.Equal(before, (google.Uploads, google.Downloads));
        Assert.Equal("one", a.Library.Day(a.Days.Today)!.Picks[0].Id);
        Assert.Equal("two", b.Library.Day(b.Days.Today)!.Picks[0].Id);
    }

    [Fact]
    public async Task WhenTwoSaveAtOnceNothingIsLost()
    {
        var (a, b) = (Make("A"), Make("B"));
        await ConnectGoogle(a); await ConnectGoogle(b); await a.Syncing.Now(false);
        a.Save("a"); b.Save("b");
        google.BeforeUpload = () => b.Syncing.Now(false).GetAwaiter().GetResult();
        await a.Syncing.Now(false); await b.Syncing.Now(false); await a.Syncing.Now(false);
        Assert.Equal(("a b", "a b"), (a.Finds, b.Finds));
    }

    [Fact]
    public async Task ADamagedFileOfAnotherDeviceStopsNobodyAndAnOwnOneIsMadeAgain()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); await ConnectGoogle(a); await ConnectGoogle(b);
        google.Files[0] = google.Files[0] with { Bytes = [1, 2, 3] };
        b.Save("b"); await b.Syncing.Now(false);
        Assert.Null(b.Syncing.GoogleProblem);
        Assert.Equal("a b", b.Finds);
        await a.Syncing.Now(false);
        Assert.Null(a.Syncing.GoogleProblem);
        Assert.Equal("a b", a.Finds);
        Assert.NotEqual(3, google.Files[0].Bytes.Length);
    }

    [Fact]
    public async Task AFileFromANewerVersionAsksForAnUpdate()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); await ConnectGoogle(a); await ConnectGoogle(b);
        using var packed = new MemoryStream();
        using (var zip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest)) zip.Write("""{"Format":99}"""u8);
        google.Files[0] = google.Files[0] with { Bytes = packed.ToArray() };
        await b.Syncing.Now(false);
        Assert.Contains("newer version", b.Syncing.GoogleProblem);
        Assert.Equal("a", b.Finds);
    }

    [Fact]
    public async Task WhenGoogleRemovedTheOwnFileItIsMadeAgain()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); await ConnectGoogle(a);
        google.Files.Clear(); await a.Syncing.Now(false);
        Assert.Single(google.Files);
        // Gone just between looking and sending.
        a.Save("more"); google.BeforeUpload = google.Files.Clear;
        await a.Syncing.Now(false);
        Assert.Null(a.Syncing.GoogleProblem);
        await ConnectGoogle(b);
        Assert.Equal("a more", b.Finds);
    }

    [Fact]
    public async Task FilesOfDevicesThatAreLongGoneAreTidiedUpAndNothingIsLost()
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("a"); await ConnectGoogle(a);
        google.Files[0] = google.Files[0] with { At = DateTimeOffset.UtcNow.AddDays(-200) };
        await ConnectGoogle(b); await b.Syncing.Now(false);
        Assert.Equal("a", b.Finds);
        Assert.Single(google.Files);
        // The old device comes back.
        a.Save("back"); await a.Syncing.Now(false); await b.Syncing.Now(false);
        Assert.Equal("a back", b.Finds);
    }

    [Fact]
    public async Task SayingNoConnectsNothing()
    {
        var a = Make("A");
        Task<string>? browser = null;
        var error = await Assert.ThrowsAsync<GoogleException>(() => a.Syncing.ConnectGoogle(page => browser = Allow(page, "error=access_denied"), default));
        Assert.Contains("not allowed", error.Message);
        Assert.Contains("not allowed", await browser!);
        google.Unticked = true;
        error = await Assert.ThrowsAsync<GoogleException>(() => a.Syncing.ConnectGoogle(page => browser = Allow(page), default));
        Assert.Contains("tick", error.Message);
        await browser!;
        Assert.False(a.Syncing.Any || a.Syncing.On);
        Assert.Empty(google.Files);
    }

    [Fact]
    public async Task OnlyTheRightBrowserAnswerCounts()
    {
        var a = Make("A");
        Task? browser = null;
        await a.Syncing.ConnectGoogle(page => browser = Visit(page), default);
        await browser!;
        Assert.True(a.Syncing.Google.Connected);

        static async Task Visit(Uri page)
        {
            string home = Uri.UnescapeDataString(page.Query.Split("redirect_uri=")[1].Split('&')[0]);
            using var web = new HttpClient();
            Assert.Equal(System.Net.HttpStatusCode.NotFound, (await web.GetAsync(home + "/favicon.ico")).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, (await web.GetAsync(home + "/?state=other&code=evil")).StatusCode);
            // Something that connects and says nothing must not hold up the browser.
            using var silent = new System.Net.Sockets.TcpClient("127.0.0.1", new Uri(home).Port);
            await Allow(page);
        }
    }

    [Fact]
    public async Task WaitingForTheBrowserCanBeStoppedAndDoesNotHoldUpSyncing()
    {
        var a = Make("A");
        await Connect(a);
        using var stop = new CancellationTokenSource();
        var waiting = a.Syncing.ConnectGoogle(_ => { }, stop.Token);
        a.Save("x"); int before = cloud.Uploads;
        await a.Syncing.Now(false).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(cloud.Uploads > before);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(a.Syncing.Google.Connected);
    }

    [Fact]
    public async Task ProblemsAreExplained()
    {
        var a = Make("A");
        await ConnectGoogle(a); await a.Syncing.Start();
        google.Offline = true; a.Save("a"); await a.Syncing.Now(false);
        Assert.Contains("Google could not be reached", a.Syncing.GoogleProblem);
        Assert.True(a.Syncing.Waiting);
        google.Offline = false; google.Full = true; await a.Syncing.Now(false);
        Assert.Contains("full", a.Syncing.GoogleProblem);
        google.Full = false; google.TurnedOff = true; await a.Syncing.Now(false);
        Assert.Contains("try again", a.Syncing.GoogleProblem);
        google.TurnedOff = false; await a.Syncing.Now(false);
        Assert.Null(a.Syncing.GoogleProblem);
        a.Restart(); google.Ended = true; await a.Syncing.Now(false);
        Assert.Contains("connect it again", a.Syncing.GoogleProblem);
        await a.Syncing.DisconnectGoogle(default);
        Assert.False(a.Syncing.Any || a.Syncing.On);
        Assert.Equal("a", a.Finds);
    }

    [Fact]
    public async Task WhatComesFromGoogleGoesToTheOtherWaysToo()
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        await ConnectGoogle(a); await ConnectGoogle(b); await Connect(b); await Connect(d);
        a.Save("from a"); d.Save("from d");
        await a.Syncing.Now(false); await d.Syncing.Now(false);
        for (int turn = 0; turn < 2; turn++) await b.Syncing.Now(false);
        await a.Syncing.Now(false); await d.Syncing.Now(false);
        Assert.Equal(("from a from d", "from a from d"), (a.Finds, d.Finds));
        await b.Syncing.DisconnectGoogle(default);
        Assert.True(b.Syncing.On && b.Syncing.Any);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ADeviceThatJoinsKeepsAFindRemovedElsewhere(bool google)
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        a.Save("x"); await ConnectCloud(a, google); await ConnectCloud(b, google);
        b.Library.SaveFinds([]); await b.Syncing.Now(false);
        // The file of A still has it, because A has been off since.
        d.Save("x"); await ConnectCloud(d, google);
        Assert.Equal("x", d.Finds);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task ADeviceThatComesBackNeverEmptiesANote(bool google)
    {
        var (a, b) = (Make("A"), Make("B"));
        await ConnectCloud(a, google); await ConnectCloud(b, google);
        await (google ? a.Syncing.DisconnectGoogle(default) : a.Syncing.DisconnectDropbox(default));
        b.Save("x", "note"); await b.Syncing.Now(false);
        a.Save("x"); await ConnectCloud(a, google); await b.Syncing.Now(false);
        Assert.Equal(("x=note", "x=note"), (a.Finds, b.Finds));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task PicksShownElsewhereStayAheadOfPicksThatAreOnlyReady(bool google)
    {
        var (a, b, d) = (Make("A"), Make("B"), Make("D"));
        foreach (var device in new[] { a, b, d }) await ConnectCloud(device, google);
        var tomorrow = b.Days.Today.AddDays(1);
        Prepared Ready(Device device, string id) => new(device.Days.Fingerprint(), Sample.Day(tomorrow.ToString("yyyy-MM-dd"), Sample.Pick(id: id)));
        b.Library.SavePrepared(Ready(b, "aaa")); await b.Syncing.Now(false);
        a.Library.AddDay(Sample.Day(tomorrow.ToString("yyyy-MM-dd"), Sample.Pick(id: "zzz")));
        await a.Syncing.Now(false); await b.Syncing.Now(false);
        Assert.Equal("zzz", b.Library.Prepared!.Day.Picks[0].Id);
        // Also when a third device that knew nothing of it sends what it had ready, over another way.
        d.Library.SavePrepared(Ready(d, "aab"));
        await Pair(b, d, Number());
        Assert.Equal("zzz", b.Library.Prepared!.Day.Picks[0].Id);
        Assert.Equal("zzz", d.Library.Prepared!.Day.Picks[0].Id);
    }

    [Theory, InlineData("Google"), InlineData("Dropbox"), InlineData("Wi-Fi")]
    public async Task WhatComesWithANewWayGoesOutTheOldOnesToo(string way)
    {
        var (a, b) = (Make("A"), Make("B"));
        a.Save("x");
        if (way == "Dropbox") await ConnectGoogle(b); else await Connect(b);
        await b.Syncing.Start();
        int before = google.Uploads + cloud.Uploads;
        if (way == "Google") { await ConnectGoogle(a); before++; await ConnectGoogle(b); before++; }
        else if (way == "Dropbox") { await Connect(a); before++; await Connect(b); before += cloud.Uploads - 1; }
        else await Pair(a, b, Number());
        Assert.Equal("x", b.Finds);
        Assert.True(b.Syncing.Waiting || google.Uploads + cloud.Uploads > before);
    }

    [Fact]
    public async Task ACopyWithoutTheSecretSaysSoAndDoesNotWaitForGoogle()
    {
        var a = Make("A");
        await ConnectGoogle(a);
        using var without = new Syncing(a.Library, a.Days, a.Vault, (work, _) => { work(); return Task.CompletedTask; }, "A", clock, WifiPlaces.Here, new Pass(cloud, google, service));
        await without.Start(); a.Save("q"); await without.Now(false);
        Assert.Contains("cannot use Google", without.GoogleProblem);
        Assert.False(without.Waiting);
        await without.DisconnectGoogle(default);
        Assert.False(without.Any);
    }

    [Fact]
    public async Task TheClockOfGoogleDecidesWhatIsOld()
    {
        var (a, b) = (Make("A"), Make("B"));
        await ConnectGoogle(a);
        google.Files[0] = google.Files[0] with { At = DateTimeOffset.UtcNow.AddDays(-200) };
        google.Now = DateTimeOffset.UtcNow.AddDays(-190);
        await ConnectGoogle(b);
        Assert.Equal(2, google.Files.Count);
    }

    private Task ConnectCloud(Device device, bool useGoogle) => useGoogle ? ConnectGoogle(device) : Connect(device);

    [Fact]
    public void WithoutItsSecretGoogleIsNotOffered()
    {
        var a = Make("A");
        Assert.True(a.Syncing.Google.Available);
        using var without = new GoogleSync(a.Vault, a.Syncing, null);
        Assert.False(without.Available);
    }

    [Theory]
    [InlineData("""{"installed":{"client_id":"607984612134-2v8ka0rc0b20qnjobhd48lodv3l69bsj.apps.googleusercontent.com","client_secret":"s"}}""", "s")]
    [InlineData("""{"installed":{"client_id":"another","client_secret":"s"}}""", null)]
    [InlineData("""{"web":{}}""", null)]
    [InlineData("nothing", null)]
    [InlineData(null, null)]
    public void OnlyTheFileForThisAppIsUsed(string? file, string? secret) => Assert.Equal(secret, GoogleApp.ReadSecret(file));
}
