using System.Text.Json.Nodes;

namespace DailyFinds;

public class FeatureTests
{
    [Fact]
    public void EveryPlatformIsOffered() => Assert.Equal(
        ["Spotify", "Apple Music", "YouTube", "YouTube Music", "Deezer", "Tidal", "Amazon Music", "Qobuz", "Bandcamp", "SoundCloud",
         "Pandora", "iHeart", "Audiomack", "Anghami", "KKBOX", "LINE Music", "Melon", "Yandex Music", "Bilibili", "Niconico", "Internet Archive"], Platforms.Names);

    [Fact]
    public void TheLabelSaysWhetherItIsTheRightPage()
    {
        var pick = Sample.Pick(links: new() { ["Deezer"] = "https://www.deezer.com/track/1" });
        Assert.Equal(new PlatformLink(new("https://www.deezer.com/track/1"), true, "Open in Deezer", "Opened in Deezer."), Platforms.For("Deezer", pick));
        var search = Platforms.For("Spotify", pick);
        Assert.False(search.Exact);
        Assert.Equal("Search Spotify", search.Label);
    }

    [Theory]
    [InlineData("AC/DC")]
    [InlineData("Simon & Garfunkel")]
    [InlineData("C#")]
    [InlineData("\"Heroes\"")]
    [InlineData("椎名林檎")]
    [InlineData("50% + ? 100")]
    public void NamesSurviveEverySearchAddress(string title)
    {
        foreach (string platform in Platforms.Names)
        {
            var link = Platforms.For(platform, Sample.Pick(title: title, artist: "Björk"));
            Assert.Equal("https", link.Address.Scheme);
            Assert.Equal("", link.Address.Fragment);
            Assert.Contains($"Björk {title}", Uri.UnescapeDataString(link.Address.AbsoluteUri));
            Assert.Equal(platform, Platforms.Of(link.Address.AbsoluteUri));
        }
    }

    [Fact]
    public void AnArtistIsSearchedByNameOnly() =>
        Assert.EndsWith("/Artist", Platforms.For("Spotify", Sample.Pick(PickKind.Artist, title: "Artist", artist: "Artist")).Address.AbsoluteUri);

    [Theory]
    [InlineData("http://www.deezer.com/track/1")]
    [InlineData("https://www.deezer.com.evil.example/track/1")]
    [InlineData("https://notdeezer.com/track/1")]
    [InlineData("file:///c:/windows/system32/calc.exe")]
    [InlineData("https://www.deezer.com@evil.example/")]
    public void UnsafeAddressesAreNotLinks(string address)
    {
        Assert.Null(Platforms.Of(address));
        Assert.False(Platforms.For("Deezer", Sample.Pick(links: new() { ["Deezer"] = address })).Exact);
    }

    [Fact]
    public void SharedTextReadsWell()
    {
        var link = new PlatformLink(new("https://example.com/a"), true, "", "");
        Assert.Equal("Song: Title by Artist (1991, dream pop)\r\nhttps://example.com/a", ShareText.For(Sample.Pick(), link));
        Assert.Equal("Artist: Artist (dream pop)\r\nhttps://example.com/a", ShareText.For(Sample.Pick(PickKind.Artist, title: "Artist", year: null), link));
        Assert.Equal("Album: Title by Artist\r\nhttps://example.com/a", ShareText.For(Sample.Pick(PickKind.Album, year: null, genreName: ""), link));
    }

    [Fact]
    public void RowsReadAsPromised()
    {
        Assert.Equal("Song: Title by Artist, 1991, dream pop", ShareText.Row(Sample.Pick()));
        Assert.Equal("Artist: Name, dungeon synth, active since 2017", ShareText.Row(Sample.Pick(PickKind.Artist, title: "Name", artist: "Name", year: 2017, genreName: "dungeon synth")));
        Assert.Equal("On this day: Title by Artist, 1974", ShareText.Row(Sample.Pick(PickKind.Album, year: 1974, genreName: ""), "On this day"));
    }

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("27", 1, 1)]
    [InlineData("25,26", 2, 2)]
    [InlineData("25,26,27", 3, 3)]
    [InlineData("24,25", 0, 2)]
    [InlineData("20,21,22,26,27", 2, 3)]
    [InlineData("26,27,28", 2, 3)]
    public void StreaksCount(string days, int current, int best) => Assert.Equal((current, best),
        Streak.Count(days.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(day => new DateOnly(2026, 12, int.Parse(day))), new(2026, 12, 27)));

    [Fact]
    public void ExportsAreCompleteAndSafe()
    {
        Find[] finds = [new(Sample.Pick(title: "One, \"Two\""), new(2026, 12, 27), "line one\nline two"), new(Sample.Pick(title: "=HYPERLINK(1)", artist: "-Minus"), new(2026, 12, 26), "@note")];
        string csv = FindsExport.Csv(finds);
        Assert.StartsWith("Date,Kind,Title,Artist,Year,Genre,Note,From\r\n", csv);
        Assert.Contains("2026-12-27,Song,\"One, \"\"Two\"\"\",Artist,1991,dream pop,\"line one\nline two\"", csv);
        Assert.Contains("'=HYPERLINK(1),'-Minus,1991,dream pop,'@note", csv);
        string text = FindsExport.Text(finds);
        Assert.Contains("Song: One, \"Two\" by Artist (1991, dream pop)", text);
        Assert.Contains("line two", text);
    }

    private static string Track(string title, string artist, int code, string preview) => new JsonObject
    {
        ["title"] = title, ["artist"] = new JsonObject { ["name"] = artist, ["id"] = 5 }, ["explicit_content_lyrics"] = code,
        ["preview"] = preview, ["link"] = "https://www.deezer.com/track/1"
    }.ToJsonString();

    private static Task<PreviewHit?> Preview(FakeWeb web, Pick pick, LyricsChoice lyrics = LyricsChoice.Any) =>
        new PreviewFinder(new Http(web, new FastClock())).Find(pick, lyrics, CancellationToken.None);

    [Fact]
    public async Task DeezerIsTriedBeforeApple()
    {
        var web = new FakeWeb().File("track/isrc", "deezer-isrc").File("itunes", "itunes-song");
        var hit = await Preview(web, Sample.Pick(title: "Heaven or Las Vegas", artist: "Cocteau Twins", isrc: "GBAFL9000039"));
        Assert.Contains("dzcdn", hit!.Audio.Host);
        Assert.DoesNotContain(web.Asked, address => address.Contains("itunes"));
    }

    [Fact]
    public async Task AppleHelpsWhenDeezerHasNothing()
    {
        var web = new FakeWeb().Text("api.deezer.com", """{"data":[]}""").File("itunes", "itunes-song");
        Assert.EndsWith("itunes.apple.com", (await Preview(web, Sample.Pick(title: "Heaven or Las Vegas", artist: "Cocteau Twins")))!.Audio.Host);
    }

    [Fact]
    public async Task ADifferentSongIsNeverPlayed()
    {
        var web = new FakeWeb().File("api.deezer.com/search", "deezer-song").File("itunes", "itunes-song");
        Assert.Null(await Preview(web, Sample.Pick(title: "Something Else", artist: "Cocteau Twins")));
    }

    [Fact]
    public async Task AnArtistPlaysTheirTopSongWithinTheLyricsChoice()
    {
        var web = new FakeWeb().Text("/top", $$"""{"data":[{{Track("Rude", "Artist", 1, "https://a.dzcdn.net/rude.mp3")}},{{Track("Silent", "Artist", 0, "")}},{{Track("Clean", "Artist", 0, "https://a.dzcdn.net/clean.mp3")}}]}""");
        var pick = Sample.Pick(PickKind.Artist, title: "Artist", links: new() { ["Deezer"] = "https://www.deezer.com/artist/5" });
        Assert.Equal("Rude", (await Preview(web, pick))!.Title);
        Assert.Equal("Clean", (await Preview(web, pick, LyricsChoice.NonExplicitOnly))!.Title);
    }

    [Fact]
    public async Task AnArtistWithNoKnownPageIsFoundThroughTheSongThatLedToThem()
    {
        var web = new FakeWeb().Text("api.deezer.com/search", $$"""{"data":[{{Track("Known Song", "Artist", 0, "https://a.dzcdn.net/known.mp3")}}]}""")
            .Text("artist/5/top", $$"""{"data":[{{Track("Top Song", "Artist", 0, "https://a.dzcdn.net/top.mp3")}}]}""");
        Assert.Equal("Top Song", (await Preview(web, Sample.Pick(PickKind.Artist, title: "Artist") with { StartWith = "Known Song" }))!.Title);
        Assert.Null(await Preview(web, Sample.Pick(PickKind.Artist, title: "Artist") with { StartWith = "Unknown Song" }));
    }

    [Fact]
    public async Task AnAlbumPlaysItsFirstTrackWithAPreview()
    {
        var web = new FakeWeb().File("search/album", "deezer-album-search").File("deezer.com/album/", "deezer-album");
        var hit = await Preview(web, Sample.Pick(PickKind.Album, title: "Heaven or Las Vegas", artist: "Cocteau Twins"));
        Assert.Equal("Cherry-coloured Funk", hit!.Title, ignoreCase: true);
    }

    [Fact]
    public async Task OnlySecureAudioIsPlayed()
    {
        var web = new FakeWeb().Text("api.deezer.com/search", $$"""{"data":[{{Track("Title", "Artist", 0, "http://a.dzcdn.net/x.mp3")}}]}""");
        Assert.Null(await Preview(web, Sample.Pick()));
    }

    private const string Busy = "api.deezer.com", NoSongs = """{"results":[]}""";

    [Theory]
    [InlineData(PickKind.Album)]
    [InlineData(PickKind.Song)]
    public async Task ADeezerThatIsDownIsNotTakenForNoPreview(PickKind kind)
    {
        var web = new FakeWeb().Text(Busy, "{}", System.Net.HttpStatusCode.ServiceUnavailable).Text("itunes", NoSongs);
        await Assert.ThrowsAsync<SourceException>(() => Preview(web, Sample.Pick(kind)));
    }

    [Fact]
    public async Task AnAppleThatIsDownIsNotTakenForNoPreview()
    {
        var web = new FakeWeb().Text(Busy, """{"data":[]}""").Text("itunes", "{}", System.Net.HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<SourceException>(() => Preview(web, Sample.Pick()));
        // Apple is never asked about albums, so there the answer is certain.
        Assert.Null(await Preview(web, Sample.Pick(PickKind.Album)));
    }

    [Fact]
    public async Task AppleStillHelpsWhenDeezerIsDown()
    {
        var web = new FakeWeb().Text(Busy, "{}", System.Net.HttpStatusCode.ServiceUnavailable).File("itunes", "itunes-song");
        Assert.NotNull(await Preview(web, Sample.Pick(title: "Heaven or Las Vegas", artist: "Cocteau Twins")));
    }
}
