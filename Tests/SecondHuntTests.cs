using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DailyFinds;

public sealed class SecondHuntTests : IDisposable
{
    private static readonly GenreCatalogue Genres = new([new("r1", "rock", "Rock", [], 1000, null)]);
    private readonly TempFolder folder = new();
    private readonly FastClock clock = new();
    private readonly Library library;

    public SecondHuntTests() => library = new(folder.Path);
    public void Dispose() => folder.Dispose();

    private DayService Service() => new(library, new Picker(FakeMusic.Endless(), Genres, new Random(1)), Genres, clock);

    [Fact]
    public async Task APreparedAiArtistIsLeftOutOnceItIsKnown()
    {
        library.SaveChoices(Choices.Default with { Ai = AiChoice.LeaveOut });
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item(year: 2025), FakeMusic.Item(year: 2025)] };
        var days = new DayService(library, new Picker(music, Genres, new Random(1)), Genres, clock);
        await days.GetToday(default);
        await days.PrepareTomorrow(default);
        var known = library.Prepared!.Day.Picks.First(pick => pick.Kind == PickKind.Artist);
        library.SavePages(new(known.ArtistIds[0], [], [], new(2026, 12, 27), AiLevel.Artist));
        clock.Set(new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var shown = days.Ready()!;
        Assert.Equal(new DateOnly(2026, 12, 28), shown.Date);
        Assert.DoesNotContain(shown.Picks, pick => pick.Kind == PickKind.Artist);
        Assert.Equal(2, shown.Picks.Count);
    }

    [Theory]
    [InlineData("÷ by Ed Sheeran", "× by Ed Sheeran", false)]
    [InlineData("÷ by Ed Sheeran", "÷ by Ed Sheeran", true)]
    [InlineData("Hold On - 2011 Remaster by Adele", "Hold On - Remastered 2009 by Yes", false)]
    [InlineData("Hold On - 2011 Remaster by Adele", "Hold On by Adele", true)]
    [InlineData("Stand by Me by Ben E. King", "Stand By Me (Remastered) by Ben E King", true)]
    [InlineData("Stand by Me by Ben E. King", "Stand by Me by Oasis", false)]
    public void NeverAgainKnowsTitlesOfSignsAndRemasters(string blocked, string other, bool same)
    {
        Assert.Equal(same, new BlockRules([new(BlockTarget.Album, "m1", blocked)], Genres).Blocked(PickKind.Album, "m2", other, ["a"], []));
    }

    [Fact]
    public void FindsWithTitlesOfSignsCanBeAddedAndFound()
    {
        library.Keep(Sample.Pick(PickKind.Album, "m1", "÷", "Ed Sheeran"), new(2026, 12, 27), "");
        Assert.False(library.HasFind(Sample.Pick(PickKind.Album, "m2", "×", "Ed Sheeran")));
        Assert.True(library.HasFind(Sample.Pick(PickKind.Album, "m3", "÷", "Ed Sheeran")));
        Assert.NotNull(new PickLists(library).Finds("÷", null, "")[0].Pick);
        Assert.Null(new PickLists(library).Finds("×", null, "")[0].Pick);
    }

    /// <summary>A small country as the music service answers: always in the same order, and never more than 100 at once.</summary>
    private sealed class SmallCountry(int artists, int each) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
        {
            string address = Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri), body = "{}";
            int skip = Regex.Match(address, @"offset=(\d+)") is { Success: true } found ? int.Parse(found.Groups[1].Value) : 0;
            if (address.Contains("/ws/2/artist"))
                body = $$"""{"count":{{artists}},"artists":[{{string.Join(',', Enumerable.Range(0, artists).Skip(skip).Take(100).Select(at => $$"""{"id":"a{{at}}","name":"Artist {{at}}","country":"GH"}"""))}}]}""";
            else if (address.Contains("/ws/2/release"))
                body = $$"""{"count":{{artists * each}},"releases":[{{string.Join(',', Enumerable.Range(0, artists * each).Skip(skip).Take(100).Select(at => $$"""{"id":"r{{at}}","title":"Album {{at}}","release-group":{"id":"g{{at}}","title":"Album {{at}}","primary-type":"Album"},"artist-credit":[{"name":"Artist {{at / each}}","artist":{"id":"a{{at / each}}","name":"Artist {{at / each}}"} } ] }"""))}}]}""";
            else if (address.Contains("popularity")) body = "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Theory]
    [InlineData(80, 1)]
    [InlineData(80, 4)]
    public async Task EveryArtistOfASmallCountryCanComeUp(int artists, int each)
    {
        var music = new MusicService(new Http(new SmallCountry(artists, each), clock));
        var seen = new HashSet<string>();
        for (int turn = 0; turn < 200; turn++)
            foreach (var item in await music.ByCountry(new(new("GH", "Ghana", "Africa", ["aka"], artists), PickKind.Album, [], true, false, Popularity.Balanced, turn / 200.0), default)) seen.Add(item.Artists[0].Id);
        Assert.Equal(artists, seen.Count);
    }

    private static void In(string culture, Action run)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new(culture);
        try { run(); }
        finally { CultureInfo.CurrentCulture = before; }
    }

    private sealed class Listening : HttpMessageHandler
    {
        internal string Heard = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
        {
            Heard += request.Content == null ? "" : WebUtility.UrlDecode(await request.Content.ReadAsStringAsync(c));
            return new(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("ar-SA")]
    [InlineData("en-US")]
    public void OnThisDayAsksForTheRightDateInEveryCalendar(string culture) => In(culture, () =>
    {
        var web = new Listening();
        new MusicService(new Http(web, clock)).OnThisDay(new(2026, 12, 28), default).Wait();
        Assert.Contains("1984-12-28T00:00:00Z", web.Heard);
    });

    private const string Busy = """{"error":{"type":"Exception","message":"Quota limit exceeded","code":4}}""";

    [Fact]
    public async Task ABusyPreviewServiceIsNotTakenForNoPreview()
    {
        var web = new FakeWeb().Text("api.deezer.com", Busy).Text("itunes.apple.com", """{"resultCount":0,"results":[]}""");
        await Assert.ThrowsAsync<SourceException>(() => new PreviewFinder(new Http(web, clock)).Find(Sample.Pick(), LyricsChoice.Any, default));
    }

    [Fact]
    public async Task ADeezerErrorThatSaysNothingIsThereIsJustNothing()
    {
        var web = new FakeWeb().Text("api.deezer.com", """{"error":{"type":"DataException","message":"no data","code":800}}""");
        Assert.NotNull(await new Http(web, clock).Json("https://api.deezer.com/track/1", default));
    }

    [Fact]
    public async Task AChartThatCouldNotBeReadIsAskedForAgain()
    {
        string page = System.Text.Json.JsonSerializer.Serialize(new { parse = new { wikitext = new Dictionary<string, string> { ["*"] = "{|\n! No.\n|-\n| 1 || \"Song\" || Artist\n|}" } } });
        string now = """{"error":{"code":"ratelimited","info":"Too many"}}""";
        int asked = 0;
        var web = new FakeWeb().Add("en.wikipedia.org", () => { asked++; return new(HttpStatusCode.OK) { Content = new StringContent(now) }; });
        var music = new MusicService(new Http(web, clock));
        try { Assert.Empty(await music.HitsOf(1984, default)); } catch (SourceException) { }
        now = page;
        Assert.Equal("Song", Assert.Single(await music.HitsOf(1984, default)).Title);
        now = """{"error":{"code":"missingtitle"}}""";
        Assert.Empty(await music.HitsOf(1900, default));
        int before = asked;
        Assert.Empty(await music.HitsOf(1900, default));
        Assert.Equal(before, asked);
    }

    [Fact]
    public async Task AFileHeldForAMomentIsStillSaved()
    {
        // Only Windows keeps others out of an open file.
        if (!OperatingSystem.IsWindows()) return;
        library.Keep(Sample.Pick(), new(2026, 12, 27), "");
        var held = new FileStream(folder.File("Finds.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () => { await Task.Delay(300); held.Dispose(); });
        library.Keep(Sample.Pick(id: "2"), new(2026, 12, 27), "");
        await release;
        Assert.Equal(2, new Library(folder.Path).Finds.Count);
    }

    [Fact]
    public async Task AClockThatWasAYearAheadDoesNotStopNewPicks()
    {
        foreach (string date in new[] { "2027-12-27", "2027-12-28" }) library.AddDay(Sample.Day(date, Sample.Pick(id: date)));
        var day = (await Service().GetToday(default)).Day!;
        Assert.Equal(new DateOnly(2026, 12, 27), day.Date);
        Assert.Equal(3, library.Days.Count);
        clock.Set(new(2027, 12, 28, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal("2027-12-28", Assert.Single(Service().Ready()!.Picks).Id);
    }

    [Theory]
    [InlineData("de-DE", ';')]
    [InlineData("nl-NL", ';')]
    [InlineData("en-US", ',')]
    public void TheSpreadsheetUsesWhatThisComputerSeparatesWith(string culture, char sign) => In(culture, () =>
    {
        string[] lines = FindsExport.Csv([new(Sample.Pick(title: "A, B"), new(2026, 12, 27), "x;=1+1;y")]).Split("\r\n");
        Assert.Equal(string.Join(sign, "Date", "Kind", "Title", "Artist", "Year", "Genre", "Note", "From"), lines[0]);
        Assert.Contains("\"x;=1+1;y\"", lines[1]);
        Assert.Contains("\"A, B\"", lines[1]);
    });
}
