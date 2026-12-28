using System.Net;
using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>What the review of the alphabet, site and region work found.</summary>
public sealed class SecondReviewTests : IDisposable
{
    private const string Id = "9e43f449-dc34-4e60-ac60-a9ecd21529f8", Artist = "b539e453-c4fe-47e3-8a07-8517eac74429", Nothing = """{"data":[],"results":[]}""";
    private readonly TempFolder folder = new();
    private readonly FastClock clock = new();
    public void Dispose() => folder.Dispose();
    private ArtistGuide Guide(FakeWeb web) => new(new Http(web, clock), new Library(folder.Path), clock);
    private PreviewFinder Finder(FakeWeb web) { var http = new Http(web, clock); return new(http, new ArtistGuide(http, new Library(folder.Path), clock)); }
    private static Pick Song(string? isrc = null) => Sample.Pick(PickKind.Song, Id, "Right Song", "Artist", [Artist], isrc: isrc);

    [Fact]
    public async Task ABusyMusicBrainzIsStillNoPreviewFound()
    {
        var web = new FakeWeb().Text("musicbrainz.org", "", HttpStatusCode.ServiceUnavailable).Text("search", Nothing);
        Assert.Null(await Finder(web).Find(Song(), LyricsChoice.Any, default));
        Assert.Empty(await Guide(web).WhereToStart(Song(), LyricsChoice.Any, default));
    }

    [Theory]
    [InlineData("Totally Different Song", "Artist")]
    [InlineData("Right Song", "Karaoke Crew")]
    public async Task ACodeMustFitBothTheTitleAndTheArtist(string title, string artist)
    {
        var web = new FakeWeb().Text("track/isrc:X1", $$"""{"id":7,"title":"{{title}}","preview":"https://a.example/wrong.mp3","artist":{"id":666,"name":"{{artist}}"} }""").Text("search", Nothing)
            .Text("artist/666/top", """{"data":[{"id":1,"title":"Hit","artist":{"id":666}}]}""");
        Assert.Null(await Finder(web).Find(Song("X1"), LyricsChoice.Any, default));
        Assert.Empty(await Guide(web).WhereToStart(Song("X1"), LyricsChoice.Any, default));
    }

    [Fact]
    public async Task ACountryRestsWithItsRegions()
    {
        var genres = new GenreCatalogue([new("r1", "rock", "Rock", [], 1000, null)]);
        var places = new CountryCatalogue([new("GB", "United Kingdom", "Europe", ["eng"], 1000), new("GB-SCT", "Scotland", "Europe", ["gla"], 1000, ["Scotland"]),
            new("GB-WLS", "Wales", "Europe", ["cym"], 1000, ["Wales"]), new("GH", "Ghana", "Africa", ["aka"], 1000)]);
        var before = Sample.Day("2026-12-24", Sample.Pick(PickKind.Song, "z") with { CountryCode = "GB" });
        async Task<string?> Next(int seed, string[] codes, DayPicks day) => Assert.Single((await new Picker(new FakeMusic { Country = _ => [FakeMusic.Item()] }, genres, new Random(seed), places)
            .Pick(new(new(2026, 12, 27), [PickKind.Song], Choices.Default with { AllCountries = false, CountryCodes = [.. codes] }, [], [day], false), default)).Picks).CountryCode;
        for (int seed = 0; seed < 20; seed++)
        {
            Assert.Equal("GH", await Next(seed, ["GB", "GB-SCT", "GB-WLS", "GH"], before));
            // With only regions of one country, those still take turns.
            Assert.Equal("GB-WLS", await Next(seed, ["GB-SCT", "GB-WLS"], Sample.Day("2026-12-24", Sample.Pick(PickKind.Song, "z") with { CountryCode = "GB-SCT" })));
        }
    }

    [Fact]
    public void AnArtistsKnownPagesAreUsedOnce()
    {
        var more = new ArtistMore(Artist, [], [new(SiteKind.Listen, "Deezer", "https://www.deezer.com/artist/1"), new(SiteKind.Listen, "YouTube", "https://www.youtube.com/channel/abc"), new(SiteKind.Listen, "Apple Music", "https://music.apple.com/us/artist/1")], default);
        var artist = Platforms.With(Sample.Pick(PickKind.Artist, Artist, links: new() { ["Deezer"] = "https://www.deezer.com/artist/1" }), more);
        var choices = Choices.Default with { Platforms = ["YouTube"], DefaultPlatform = "YouTube" };
        Assert.Equal("https://www.youtube.com/channel/abc", Platforms.For("YouTube", artist).Address.AbsoluteUri);
        Assert.Equal(["Open in Apple Music", "Open in Deezer"], Platforms.Others(choices, artist, more).Select(link => link.Label).Order());
        // For a song the artist's page is something else than the song, so it is listed as well.
        var song = Platforms.With(Sample.Pick(PickKind.Song), more);
        Assert.False(Platforms.For("YouTube", song).Exact);
        Assert.Contains(Platforms.Others(choices, song, more), link => link.Label == "Artist's page on YouTube");
        Assert.Contains(Shops.For(Sample.Pick(PickKind.Artist, Artist), more), link => link.Label.Contains("iTunes Store"));
    }

    [Fact]
    public async Task AppleIsAskedOnceInTheUsShop()
    {
        var web = new FakeWeb().Text("ws/2/artist/", """{"name":"Artist"}""").Text("ws/2/recording/", """{"title":"Right Song"}""").Text("search", Nothing);
        await Finder(web).Find(Song() with { CountryCode = "US" }, LyricsChoice.Any, default);
        Assert.DoesNotContain(web.Asked, address => address.Contains("country=US"));
    }

    [Fact]
    public async Task AnArtistIsLookedUpOnceAtATimeAndNotAgainRightAfterAFailure()
    {
        var release = new TaskCompletionSource<HttpResponseMessage>();
        var slow = new SlowWeb(release.Task);
        var guide = new ArtistGuide(new Http(slow, clock), new Library(folder.Path), clock);
        var all = Enumerable.Range(0, 5).Select(_ => guide.More(Artist, default)).ToArray();
        release.SetResult(new(HttpStatusCode.OK) { Content = new StringContent("""{"name":"Artist"}""") });
        await Task.WhenAll(all);
        Assert.Equal(1, slow.Count);

        using var other = new TempFolder();
        var busy = new FakeWeb().Text("ws/2/artist/", "", HttpStatusCode.ServiceUnavailable);
        guide = new ArtistGuide(new Http(busy, clock), new Library(other.Path), clock);
        await Assert.ThrowsAsync<SourceException>(() => guide.More(Artist, default));
        int asked = busy.Asked.Count;
        await Assert.ThrowsAsync<SourceException>(() => guide.More(Artist, default));
        Assert.Equal(asked, busy.Asked.Count);
        clock.Set(clock.GetUtcNow().AddMinutes(11));
        await Assert.ThrowsAsync<SourceException>(() => guide.More(Artist, default));
        Assert.True(busy.Asked.Count > asked);
    }

    [Fact]
    public async Task GivingUpDoesNotStopTheOthersWhoWait()
    {
        var release = new TaskCompletionSource<HttpResponseMessage>();
        var guide = new ArtistGuide(new Http(new SlowWeb(release.Task), clock), new Library(folder.Path), clock);
        using var stop = new CancellationTokenSource();
        Task<ArtistMore?> first = guide.More(Artist, stop.Token), second = guide.More(Artist, default);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        release.SetResult(new(HttpStatusCode.OK) { Content = new StringContent("""{"name":"Artist"}""") });
        Assert.NotNull(await second);
    }

    [Theory]
    [InlineData("https://a\u200d.com/")]
    public void ABrokenAddressIsLeftOut(string address)
    {
        Assert.Empty(Sites.Read([new JsonObject { ["type"] = "official homepage", ["url"] = new JsonObject { ["resource"] = address } }]));
        Assert.Null(Platforms.Of(address));
    }

    [Theory]
    [InlineData("\u2764\uFE0F", "\u2600\uFE0F", false)]
    [InlineData("\u2764\uFE0F", "\u2764", true)]
    [InlineData("I \u2764\uFE0F You", "I \u2764 You", true)]
    public void SignsAreComparedWithoutTheirHiddenStyle(string left, string right, bool same) => Assert.Equal(same, Names.Same(left, right));

    [Fact]
    public void RegionsAreNotCountedAsMoreCountries()
    {
        var library = new Library(folder.Path);
        library.AddDay(Sample.Day("2026-12-26", Sample.Pick(PickKind.Song, "1") with { CountryCode = "GB", CountryName = "United Kingdom" }));
        library.AddDay(Sample.Day("2026-12-27", Sample.Pick(PickKind.Song, "2") with { CountryCode = "GB-SCT", CountryName = "Scotland" }));
        string text = Journey.Text(library, new([]), new(2026, 12, 27));
        Assert.Contains("Countries: 1,", text);
        Assert.Contains("Scotland: 1", text);
    }

    private sealed class SlowWeb(Task<HttpResponseMessage> answer) : HttpMessageHandler
    {
        internal int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c) { Interlocked.Increment(ref Count); return await answer.WaitAsync(c); }
    }
}
