using System.Net;
using System.Text.Json.Nodes;

namespace DailyFinds;

public class SourceTests
{
    [Fact]
    public async Task NoMoreThanFiftySongsAreAskedAboutAtOnce()
    {
        // The service fails when asked about a hundred.
        var web = new FakeWeb().Text("metadata/recording", "{}");
        await new ListenBrainz(new Http(web, new FastClock())).Describe([.. Enumerable.Range(0, 88).Select(number => "r" + number)], null, CancellationToken.None);
        int[] sizes = [.. web.Asked.Select(address => Uri.UnescapeDataString(address).Split("recording_mbids=")[1].Split('&')[0].Split(',').Length)];
        Assert.Equal(88, sizes.Sum());
        Assert.All(sizes, size => Assert.InRange(size, 1, 50));
    }

    private static readonly CancellationToken None = CancellationToken.None;
    private static MusicService Music(FakeWeb web, FastClock? clock = null) => new(new Http(web, clock ?? new FastClock()));

    private static string Album(string type, params string[] more) => new JsonObject
    {
        ["title"] = "An Album", ["primary-type"] = type, ["secondary-types"] = new JsonArray([.. more.Select(kind => (JsonNode)kind)]),
        ["first-release-date"] = "1984-05-01", ["artist-credit"] = new JsonArray(new JsonObject { ["artist"] = new JsonObject { ["id"] = "x", ["name"] = "Someone" } })
    }.ToJsonString();

    [Theory]
    [InlineData("Album", null, AlbumCheck.Good)]
    [InlineData("EP", null, AlbumCheck.Good)]
    [InlineData("Album", "Soundtrack", AlbumCheck.Good)]
    [InlineData("Single", null, AlbumCheck.Rejected)]
    [InlineData("Album", "Compilation", AlbumCheck.Rejected)]
    [InlineData("Album", "Live", AlbumCheck.Rejected)]
    [InlineData("Broadcast", null, AlbumCheck.Rejected)]
    public async Task OnlyRealAlbumsPass(string type, string? second, AlbumCheck expected)
    {
        var web = new FakeWeb().Text("release-group/a1", Album(type, second == null ? [] : [second]));
        var facts = await Music(web).CheckAlbum("a1", None);
        Assert.Equal(expected, facts.Check);
        Assert.Equal(1984, facts.Year);
    }

    [Fact]
    public async Task ARealAlbumAnswerIsRead()
    {
        var facts = await Music(new FakeWeb().File("release-group/", "mb-album")).CheckAlbum("65e2f5a8-aa88-321b-852c-a900773ec300", None);
        Assert.Equal(AlbumCheck.Good, facts.Check);
        Assert.Equal("No Angel", facts.Title);
        Assert.Equal("Dido", facts.ArtistName);
        Assert.Contains("adult alternative pop", facts.Tags!);
    }

    [Fact]
    public async Task ABusyMusicBrainzIsTriedAgainThenUnknown()
    {
        var web = new FakeWeb().Text("musicbrainz", "{\"error\": \"The MusicBrainz web server is currently busy.\"}", HttpStatusCode.ServiceUnavailable);
        Assert.Equal(AlbumCheck.Unknown, (await Music(web).CheckAlbum("a1", None)).Check);
        Assert.True(web.Asked.Count > 3);
    }

    [Fact]
    public async Task MusicBrainzIsAskedAtMostOnceASecond()
    {
        var clock = new FastClock();
        var times = new List<DateTimeOffset>();
        var web = new FakeWeb().Text("release-group", Album("Album"));
        web.OnRequest = () => { lock (times) times.Add(clock.GetUtcNow()); };
        var music = Music(web, clock);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(number => music.CheckAlbum("a" + number, None)));
        Assert.Equal(5, times.Count);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task ListenBrainzLimitsAreObeyed()
    {
        var clock = new FastClock();
        var web = new FakeWeb().Text("listenbrainz", "[]", HttpStatusCode.OK, ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset-In", "9"));
        var http = new Http(web, clock);
        await http.Json("https://api.listenbrainz.org/1/a", None);
        var before = clock.GetUtcNow();
        await http.Json("https://api.listenbrainz.org/1/b", None);
        Assert.True(clock.GetUtcNow() - before >= TimeSpan.FromSeconds(9));
    }

    [Fact]
    public async Task AWebPageInPlaceOfAnAnswerCountsAsBusy()
    {
        var web = new FakeWeb().Text("listenbrainz", "<html>sorry</html>");
        await Assert.ThrowsAsync<SourceException>(() => new Http(web, new FastClock()).Json("https://api.listenbrainz.org/1/a", None));
    }

    [Fact]
    public async Task NoConnectionIsReported()
    {
        var web = new FakeWeb().Add("listenbrainz", () => throw new HttpRequestException("no network"));
        await Assert.ThrowsAsync<SourceException>(() => Music(web).ByGenre("samba", 0, 100, 5, None));
    }

    [Fact]
    public async Task GenreSearchGivesFullCandidates()
    {
        var web = new FakeWeb().File("lb-radio/tags", "lb-radio").File("metadata/recording", "lb-metadata");
        var found = await Music(web).ByGenre("dream pop", 0, 100, 5, None);
        Assert.NotEmpty(found);
        Assert.All(found, item =>
        {
            Assert.NotEqual("", item.RecordingId);
            Assert.NotEqual("", item.Song);
            Assert.NotEmpty(item.Artists);
            Assert.All(item.SongLinks.Values.Concat(item.ArtistLinks.Values), link => Assert.StartsWith("https://", link));
        });
        Assert.Contains("tag=dream%20pop", web.Asked[0]);
    }

    [Fact]
    public async Task MissingDetailsDoNotBreakACandidate()
    {
        var web = new FakeWeb().Text("lb-radio/tags", """[{"recording_mbid":"r1"},{"recording_mbid":"r2"},{}]""")
            .Text("metadata/recording", """
                {"r1":{"recording":{"name":"Song"},"artist":{"name":"A","artists":[{"artist_mbid":"a","name":"A"}]}},
                 "r2":{"recording":{"name":null},"artist":null}, "r3":[]}
                """);
        var item = Assert.Single(await Music(web).ByGenre("samba", 0, 100, 5, None));
        Assert.Null(item.SongYear);
        Assert.Null(item.Isrc);
        Assert.Equal("", item.AlbumId);
        Assert.Empty(item.Tags);
    }

    [Fact]
    public async Task ABirthYearIsNotWhenAnArtistBegan()
    {
        var web = new FakeWeb().Text("lb-radio/tags", """[{"recording_mbid":"r1"}]""").Text("metadata/recording", """
            {"r1":{"recording":{"name":"S"},"artist":{"name":"A & B","artists":[
              {"artist_mbid":"a","name":"A","type":"Person","begin_year":1971},{"artist_mbid":"b","name":"B","type":"Group","begin_year":2007}]}}}
            """);
        Assert.Equal([null, 2007], Assert.Single(await Music(web).ByGenre("samba", 0, 100, 5, None)).Artists.Select(artist => artist.Began));
    }

    [Fact]
    public async Task WeakGenreTagsAreLeftOutWhenBetterOnesExist()
    {
        string Row(string id, int wanted) => $$"""
            "{{id}}":{"recording":{"name":"{{id}}"},"artist":{"name":"A","artists":[{"artist_mbid":"a","name":"A"}]},
            "tag":{"recording":[],"artist":[],"release_group":[{"tag":"pop","count":20},{"tag":"dream pop","count":{{wanted}} } ] } }
            """;
        var web = new FakeWeb().Text("lb-radio/tags", """[{"recording_mbid":"weak"},{"recording_mbid":"strong"}]""")
            .Text("metadata/recording", "{" + Row("weak", 1) + "," + Row("strong", 9) + "}");
        Assert.Equal("strong", Assert.Single(await Music(web).ByGenre("dream pop", 0, 100, 5, None)).RecordingId);
    }

    [Fact]
    public async Task VariousArtistsIsNotAnArtist()
    {
        var web = new FakeWeb().Text("lb-radio/tags", """[{"recording_mbid":"r1"}]""")
            .Text("metadata/recording", """{"r1":{"recording":{"name":"S"},"artist":{"name":"Various Artists","artists":[{"artist_mbid":"89ad4ac3-39f7-470e-963a-56509c546377","name":"Various Artists"}]}}}""");
        Assert.Empty(await Music(web).ByGenre("samba", 0, 100, 5, None));
    }

    [Fact]
    public async Task MusicBrainzHelpsWhenARareGenreGivesNothing()
    {
        var web = new FakeWeb().Text("lb-radio/tags", "[]").File("ws/2/recording", "mb-tag").Text("metadata/recording", "{}");
        await Music(web).ByGenre("dungeon synth", 0, 100, 5, None);
        Assert.Contains(web.Asked, address => address.Contains("musicbrainz.org/ws/2/recording"));
        Assert.Contains(web.Asked, address => address.Contains("metadata/recording"));
    }

    [Theory]
    [InlineData(1955, "Cherry Pink And Apple Blossom White", "Perez Prado")]
    [InlineData(1965, "Wooly Bully", "Sam the Sham and the Pharaohs")]
    [InlineData(1985, "Careless Whisper", "George Michael")]
    public async Task YearlyHitsAreRead(int year, string title, string artist)
    {
        var hits = await Music(new FakeWeb().File("api.php", "wiki-hits-" + year)).HitsOf(year, None);
        Assert.Equal(new Hit(year, title, artist), hits[0]);
        Assert.True(hits.Count >= 5);
        Assert.All(hits, hit => Assert.DoesNotMatch(@"[\[\]\{\}|]", hit.Title + hit.Artist));
    }

    [Fact]
    public async Task HitTablesWithOneCellPerLineAreRead()
    {
        const string table = "{| class=\"wikitable\"\n|-\n! No. !! Title !! Artist\n|-\n! scope=\"row\" | 1\n| \"[[Two Sides (song)|Two Sides]]\" / \"Other Side\"<ref name=\"x\">note</ref>\n| [[Main Act]] featuring [[Guest]]{{efn|joint}}\n|}";
        var body = new JsonObject { ["parse"] = new JsonObject { ["wikitext"] = new JsonObject { ["*"] = table } } }.ToJsonString();
        Assert.Equal([new Hit(2001, "Two Sides", "Main Act")], await Music(new FakeWeb().Text("api.php", body)).HitsOf(2001, None));
    }

    [Fact]
    public async Task AYearWithNoChartIsEmpty() => Assert.Empty(await Music(new FakeWeb().Text("api.php", """{"error":{"code":"missingtitle"}}""")).HitsOf(1931, None));

    [Fact]
    public async Task AHitIsIdentifiedWithARealAlbum()
    {
        var web = new FakeWeb().File("ws/2/recording", "mb-hit").Text("metadata/recording", """
            {"any":{"recording":{"name":"Shout","first_release_date":"1984"},"artist":{"name":"Tears for Fears","artists":[{"artist_mbid":"t","name":"Tears for Fears"}]} }}
            """);
        var found = await Music(web).Identify(new Hit(1985, "Shout", "Tears for Fears"), None);
        Assert.Equal("Shout", found!.Song);
        Assert.NotEqual("", found.AlbumId);
        Assert.InRange(found.SongYear!.Value, 1984, 1985);
    }

    [Fact]
    public async Task OnThisDayKeepsOnlyTheExactDate()
    {
        const string rows = """
            {"results":{"bindings":[
              {"title":{"value":"Right"},"artist":{"value":"A"},"d":{"value":"1980-12-28T00:00:00Z"},"mb":{"value":"m1"}},
              {"title":{"value":"Right"},"artist":{"value":"B"},"d":{"value":"1980-12-28T00:00:00Z"},"mb":{"value":"m1"}},
              {"title":{"value":"Wrong"},"artist":{"value":"A"},"d":{"value":"1980-12-01T00:00:00Z"},"mb":{"value":"m2"}},
              {"title":{"value":"Q123"},"artist":{"value":"A"},"d":{"value":"1981-12-28T00:00:00Z"},"mb":{"value":"m3"}}]}}
            """;
        var found = await Music(new FakeWeb().Text("wikidata", rows)).OnThisDay(new(2026, 12, 28), None);
        Assert.Equal(["m1", "m3"], found.Select(album => album.AlbumId));
    }

    [Fact]
    public async Task GenreTextIsShort()
    {
        string text = (await Music(new FakeWeb().File("page/summary", "wiki-summary")).GenreText("Dungeon synth", None))!;
        Assert.StartsWith("Dungeon synth is a genre", text);
        Assert.InRange(text.Length, 20, 450);
    }

    [Theory]
    [InlineData(0, Explicitness.No)]
    [InlineData(1, Explicitness.Yes)]
    [InlineData(2, Explicitness.Unknown)]
    [InlineData(6, Explicitness.Unknown)]
    public async Task DeezerLabelsAreRead(int code, Explicitness expected)
    {
        var web = new FakeWeb().Text("api.deezer.com", $$"""{"title":"Song","link":"https://www.deezer.com/track/1","artist":{"name":"Act","link":"https://www.deezer.com/artist/2"},"explicit_content_lyrics":{{code}} }""");
        var details = await Music(web).Details(PickKind.Song, "Song", "Act", "ISRC1", None);
        Assert.Equal(expected, details.Explicitness);
        Assert.Equal("https://www.deezer.com/track/1", details.Links["Deezer"]);
        Assert.Equal("https://www.deezer.com/artist/2", details.ArtistLinks["Deezer"]);
    }

    [Fact]
    public async Task AppleIsAskedWhenDeezerDoesNotKnow()
    {
        var web = new FakeWeb().File("track/isrc", "deezer-none").Text("api.deezer.com/search", """{"data":[]}""").File("itunes.apple.com", "itunes-song");
        var details = await Music(web).Details(PickKind.Song, "Heaven or Las Vegas", "Cocteau Twins", "none", None);
        Assert.Equal(Explicitness.No, details.Explicitness);
        Assert.Contains("music.apple.com", details.Links["Apple Music"]);
    }

    [Fact]
    public async Task AWrongMatchGivesNoLabelAndNoLink()
    {
        var web = new FakeWeb().File("api.deezer.com/search", "deezer-song").File("itunes.apple.com", "itunes-song");
        var details = await Music(web).Details(PickKind.Song, "Heaven or Las Vegas", "Somebody Else", null, None);
        Assert.Equal(Explicitness.Unknown, details.Explicitness);
        Assert.Empty(details.Links);
    }

    [Fact]
    public async Task AnAlbumGetsItsOwnLabelAndLink()
    {
        var web = new FakeWeb().File("search/album", "deezer-album-search").File("deezer.com/album/", "deezer-album");
        var details = await Music(web).Details(PickKind.Album, "Heaven or Las Vegas", "Cocteau Twins", null, None);
        Assert.Contains("deezer.com/album/", details.Links["Deezer"]);
        Assert.NotEqual(Explicitness.Yes, details.Explicitness);
    }

    [Theory]
    [InlineData("Heaven or Las Vegas", "Heaven Or Las Vegas (Remastered)", true)]
    [InlineData("Song", "Song - 2011 Remaster", true)]
    [InlineData("Song", "Song (Live)", false)]
    [InlineData("Beyoncé", "Beyonce", true)]
    [InlineData("The Beatles", "Beatles", true)]
    [InlineData("!!!", "???", false)]
    [InlineData("椎名林檎", "椎名林檎", true)]
    [InlineData("", "", false)]
    public void NamesAreComparedFairly(string left, string right, bool same) => Assert.Equal(same, Names.Same(left, right));

    [Theory]
    [InlineData("125ec42a-7229-4250-afc5-e057484327fe", "[unknown]", false)]
    [InlineData("9be7f096-97ec-4615-8957-8d40b5dcbc41", "[traditional]", false)]
    [InlineData("954f3f5b-37a4-490f-9a63-9ab9044a848e", "No Artist", true)]
    public async Task PlaceholdersAreNotArtists(string id, string name, bool real)
    {
        var web = new FakeWeb().Text("lb-radio/tags", """[{"recording_mbid":"r1"}]""")
            .Text("metadata/recording", $$"""{"r1":{"recording":{"name":"S"},"artist":{"name":"{{name}}","artists":[{"artist_mbid":"{{id}}","name":"{{name}}"} ] } } }""")
            .Text("release-group/", $$"""{"title":"A","primary-type":"Album","artist-credit":[{"name":"{{name}}","artist":{"id":"{{id}}","name":"{{name}}"} } ] }""");
        Assert.Equal(real ? 1 : 0, (await Music(web).ByGenre("samba", 0, 100, 5, None)).Count);
        Assert.Equal(real ? AlbumCheck.Good : AlbumCheck.Rejected, (await Music(web).CheckAlbum("a1", None)).Check);
    }
}
