namespace DailyFinds;

public sealed class ArtistGuideTests : IDisposable
{
    private const string Twins = """[{"area":"Scotland","artist_mbid":"a1","begin_year":1979,"end_year":1997,"name":"Cocteau Twins","rels":{"wikidata":"https://www.wikidata.org/wiki/Q588820"},"type":"Group"}]""";
    private static string Data(string sitelinks) => $$"""{"entities":{"Q588820":{"id":"Q588820","descriptions":{"en":{"value":"scottish rock band"} },"sitelinks":{{sitelinks}} } } }""";
    private const string Page = """{"enwiki":{"title":"Cocteau Twins"}}""";
    private readonly TempFolder folder = new();
    private readonly Library library;
    private readonly FastClock clock = new();

    public ArtistGuideTests() => library = new(folder.Path);
    public void Dispose() => folder.Dispose();
    private ArtistGuide Guide(FakeWeb web) => new(new Http(web, clock), library, clock);
    private static FakeWeb Web(string sitelinks = Page) => new FakeWeb().Text("metadata/artist", Twins).Text("wbgetentities", Data(sitelinks))
        .Text("summary/Cocteau_Twins", """{"type":"standard","extract":"Cocteau Twins were a Scottish band."}""");

    [Fact]
    public async Task AnArtistIsDescribedAndRemembered()
    {
        var web = Web();
        var about = (await Guide(web).About("a1", CancellationToken.None))!;
        Assert.Equal("About Cocteau Twins: Group from Scotland, active from 1979 to 1997. Cocteau Twins were a Scottish band.", about.Line("Cocteau Twins"));
        int asked = web.Asked.Count;
        Assert.Equal(about, await Guide(web).About("a1", CancellationToken.None));
        Assert.Equal(asked, web.Asked.Count);
        Assert.Equal(about, new Library(folder.Path).Artist("a1"));
        clock.Set(new(2027, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await Guide(web).About("a1", CancellationToken.None);
        Assert.True(web.Asked.Count > asked);
    }

    [Fact]
    public async Task WithoutAnArticleTheShortDescriptionIsUsed() =>
        Assert.EndsWith("1997. Scottish rock band.", (await Guide(Web("[]")).About("a1", CancellationToken.None))!.Line("Cocteau Twins"));

    [Theory]
    [InlineData("Person", "Brazil", 1941, null, "Artist from Brazil, born in 1941.")]
    [InlineData("Person", "Brazil", 1941, 2026, "Artist from Brazil, born in 1941, died in 2026.")]
    [InlineData("Group", null, 1979, null, "Group, active since 1979.")]
    [InlineData("Orchestra", "Cuba", null, null, "Orchestra from Cuba.")]
    [InlineData(null, "Ghana", null, null, "From Ghana.")]
    [InlineData(null, null, null, null, "nothing more is known yet.")]
    [InlineData("Group", null, null, null, "nothing more is known yet.")]
    public void FactsReadAsASentence(string? type, string? from, int? began, int? ended, string line) =>
        Assert.Equal("About X: " + line, new ArtistAbout("a", type, from, began, ended, null, default).Line("X"));

    [Fact]
    public async Task AnUnknownArtistIsRememberedToo()
    {
        var web = new FakeWeb().Text("metadata/artist", "[]");
        Assert.Contains("nothing more is known", (await Guide(web).About("a1", CancellationToken.None))!.Line("X"));
        Assert.NotNull(library.Artist("a1"));
    }

    [Fact]
    public async Task ABusyServiceIsNotRememberedAsNothing()
    {
        await Assert.ThrowsAsync<SourceException>(() => Guide(new FakeWeb().Text("metadata/artist", "", System.Net.HttpStatusCode.ServiceUnavailable)).About("a1", CancellationToken.None));
        var web = new FakeWeb().Text("metadata/artist", Twins).Text("wbgetentities", "", System.Net.HttpStatusCode.ServiceUnavailable);
        Assert.Contains("from Scotland", (await Guide(web).About("a1", CancellationToken.None))!.Line("X"));
        Assert.Null(library.Artist("a1"));
    }

    private static string Song(long id, string title, int rank, int artist = 9, int label = 0) => $$"""{"id":{{id}},"title":"{{title}}","link":"https://www.deezer.com/track/{{id}}","rank":{{rank}},"explicit_content_lyrics":{{label}},"artist":{"id":{{artist}},"name":"Band"} }""";
    private static string Album(int id, string title, int fans, string type = "album", string label = "false") => $$"""{"id":{{id}},"title":"{{title}}","link":"https://www.deezer.com/album/{{id}}","fans":{{fans}},"record_type":"{{type}}","explicit_lyrics":{{label}} }""";
    private static FakeWeb Shelf() => new FakeWeb()
        .Text("artist/9/top", $$"""{"data":[{{string.Join(',', Song(1, "Low", 10), Song(2, "Top", 900), Song(3, "Top (Live)", 800), Song(4, "Second", 700, label: 1), Song(5, "Guest", 999, artist: 8), Song(6, "Third", 600), Song(7, "Fourth", 500), Song(8, "Fifth", 400), Song(9, "Sixth", 300))}}]}""")
        .Text("artist/9/albums", $$"""{"data":[{{string.Join(',', Album(1, "Small", 1), Album(2, "Big", 90), Album(3, "Big (Deluxe)", 80), Album(4, "Only a Single", 99, "single"), Album(5, "Middle", 50, label: "true"), Album(6, "Other", 20))}}]}""");

    [Fact]
    public async Task TheBestKnownMusicComesFirst()
    {
        var artist = Sample.Pick(PickKind.Artist, "a1", "Band", "Band", ["a1"], links: new() { ["Deezer"] = "https://www.deezer.com/artist/9" });
        var found = await Guide(Shelf()).WhereToStart(artist, LyricsChoice.Any, CancellationToken.None);
        Assert.Equal(["Top", "Second", "Third", "Fourth", "Fifth", "Big", "Middle", "Other"], found.Select(pick => pick.Title));
        Assert.Equal([5, 3], found.GroupBy(pick => pick.Kind).Select(group => group.Count()));
        Assert.All(found, pick => Assert.Equal(("Band", "a1", "g1", true), (pick.ArtistName, pick.ArtistIds[0], pick.GenreId, Platforms.For("Deezer", pick).Exact)));
        Assert.Equal(found.Count, found.Select(pick => pick.Id).Distinct().Count());
        Assert.DoesNotContain(await Guide(Shelf()).WhereToStart(artist, LyricsChoice.NonExplicitOnly, CancellationToken.None), pick => pick.Title is "Second" or "Middle");
    }

    [Theory]
    [InlineData(PickKind.Song)]
    [InlineData(PickKind.Album)]
    [InlineData(PickKind.Artist)]
    public async Task TheRightArtistIsFoundThroughTheirMusic(PickKind kind)
    {
        // Two artists called Band: only the one with this music counts.
        var web = Shelf().Text("search/album?", """{"data":[{"id":70,"title":"Mine","artist":{"id":9,"name":"Band"}}]}""").Text("album/70", """{"id":70,"title":"Mine","artist":{"id":9,"name":"Band"}}""")
            .Text("search?", """{"data":[{"id":50,"title":"Other","artist":{"id":8,"name":"Band"}},{"id":51,"title":"Mine","artist":{"id":9,"name":"Band"}}]}""");
        var pick = Sample.Pick(kind, title: kind == PickKind.Artist ? "Band" : "Mine", artist: "Band") with { StartWith = kind == PickKind.Artist ? "Mine" : null };
        Assert.Equal("Top", (await Guide(web).WhereToStart(pick, LyricsChoice.Any, CancellationToken.None))[0].Title);
        Assert.Equal("Top", (await Guide(web).WhereToStart(pick with { ArtistName = "Band & Friend", MainArtist = "Band" }, LyricsChoice.Any, CancellationToken.None))[0].Title);
    }

    [Fact]
    public async Task AnArtistNobodyKnowsHasNothing() =>
        Assert.Empty(await Guide(new FakeWeb().Text("search", """{"data":[]}""")).WhereToStart(Sample.Pick(), LyricsChoice.Any, CancellationToken.None));

    [Fact]
    public async Task AKnownLinkLeadsToTheArtist()
    {
        var web = Shelf().Text("metadata/artist", """[{"artist_mbid":"artist-1","rels":{"free streaming":"https://www.deezer.com/artist/9"}}]""");
        Assert.Equal("Top", (await Guide(web).WhereToStart(Sample.Pick(), LyricsChoice.Any, CancellationToken.None))[0].Title);
    }

    [Fact]
    public async Task AnotherSongOfTheirsLeadsToTheArtist()
    {
        var web = Shelf().Text("lb-radio/artist/artist-1", """{"artist-1":[{"recording_mbid":"r1"},{"recording_mbid":"r2"}],"other":[{"recording_mbid":"r3"}]}""")
            .Text("metadata/recording", """{"r1":{"recording":{"name":"Unknown"},"artist":{"name":"Artist","artists":[{"artist_mbid":"artist-1","name":"Artist"}]}},"r2":{"recording":{"name":"Mine"},"artist":{"name":"Artist","artists":[{"artist_mbid":"artist-1","name":"Artist"}]}}}""")
            .Text("search?q=Artist%20Mine", """{"data":[{"id":51,"title":"Mine","artist":{"id":9,"name":"Artist"}}]}""");
        Assert.Equal("Top", (await Guide(web).WhereToStart(Sample.Pick(title: "Rare"), LyricsChoice.Any, CancellationToken.None))[0].Title);
        Assert.Contains(web.Asked, address => address.Contains("recording_mbids=r1,r2&"));
    }

    [Fact]
    public async Task APlaceholderIsNoArtist()
    {
        const string various = "89ad4ac3-39f7-470e-963a-56509c546377";
        Assert.Null(await Guide(Web()).About(various, CancellationToken.None));
        Assert.Empty(await Guide(Shelf()).WhereToStart(Sample.Pick(artistIds: [various]), LyricsChoice.Any, CancellationToken.None));
    }

    [Fact]
    public async Task ItNeverKeepsAnyoneWaiting()
    {
        var web = new FakeWeb { OnRequest = () => Thread.Sleep(150) }.Text("search", """{"data":[]}""");
        var guide = new ArtistGuide(new Http(web, clock), library, clock, TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAsync<SourceException>(() => guide.WhereToStart(Sample.Pick(), LyricsChoice.Any, CancellationToken.None));
        // On a busy computer the time can be over before the first question.
        Assert.InRange(web.Asked.Count, 0, 2);
    }

    [Fact]
    public async Task NewSongsHaveLongNumbers()
    {
        var web = new FakeWeb().Text("artist/9/top", $$"""{"data":[{{Song(3272232361, "Newest", 10)}}]}""").Text("artist/9/albums", """{"data":[]}""");
        var artist = Sample.Pick(PickKind.Artist, "a1", "Band", "Band", ["a1"], links: new() { ["Deezer"] = "https://www.deezer.com/artist/9" });
        Assert.Equal("deezer-song-3272232361", Assert.Single(await Guide(web).WhereToStart(artist, LyricsChoice.Any, CancellationToken.None)).Id);
    }

    [Fact]
    public async Task AnAlbumNamedAfterTheArtistProvesNothing()
    {
        var web = Shelf().Text("search/album", """{"data":[{"id":5,"title":"Band","artist":{"id":9,"name":"Band"}}]}""").Text("album/5", """{"id":5,"artist":{"id":9,"name":"Band"}}""")
            .Text("search?", """{"data":[{"id":6,"title":"Band","artist":{"id":9,"name":"Band"}}]}""")
            .Text("lb-radio/artist/a1", """{"a1":[{"recording_mbid":"r1"}]}""")
            .Text("metadata/recording", """{"r1":{"recording":{"name":"Band"},"artist":{"name":"Band","artists":[{"artist_mbid":"a1","name":"Band"}]}}}""");
        foreach (var kind in new[] { PickKind.Album, PickKind.Song })
            Assert.Empty(await Guide(web).WhereToStart(Sample.Pick(kind, "x", "Band", "Band", ["a1"]), LyricsChoice.Any, CancellationToken.None));
        // The song's own number is proof.
        web = Shelf().Text("isrc:GB1", """{"id":6,"title":"Band","artist":{"id":9,"name":"Band"}}""");
        Assert.NotEmpty(await Guide(web).WhereToStart(Sample.Pick(PickKind.Song, "x", "Band", "Band", ["a1"], isrc: "GB1"), LyricsChoice.Any, CancellationToken.None));
    }

    [Fact]
    public async Task AHalfAnswerIsKeptForAWhile()
    {
        var web = new FakeWeb().Text("metadata/artist", Twins).Text("wbgetentities", "", System.Net.HttpStatusCode.Forbidden);
        var guide = Guide(web);
        var about = await guide.About("a1", CancellationToken.None);
        int asked = web.Asked.Count;
        Assert.Equal(about, await guide.About("a1", CancellationToken.None));
        Assert.Equal(asked, web.Asked.Count);
        clock.Set(clock.GetUtcNow().AddMinutes(20));
        await guide.About("a1", CancellationToken.None);
        Assert.True(web.Asked.Count > asked);
    }

    [Fact]
    public async Task MusicFromDeezerIsPlayedByItsNumber()
    {
        // Deezer may write the artist in another script, so a search by name finds nothing.
        var web = new FakeWeb().Text("track/77", """{"id":77,"title":"First Love","preview":"https://a.example/77.mp3","artist":{"name":"Hikaru Utada"}}""")
            .Text("album/78", """{"id":78,"title":"Deep River","tracks":{"data":[{"title":"Sakura","preview":"https://a.example/78.mp3"}]}}""");
        var finder = new PreviewFinder(new Http(web, clock));
        Assert.Equal("https://a.example/77.mp3", (await finder.Find(Sample.Pick(PickKind.Song, "deezer-song-77", "First Love", "宇多田ヒカル", ["a1"]), LyricsChoice.Any, CancellationToken.None))?.Audio.AbsoluteUri);
        Assert.Equal("https://a.example/78.mp3", (await finder.Find(Sample.Pick(PickKind.Album, "deezer-album-78", "Deep River", "宇多田ヒカル", ["a1"]), LyricsChoice.Any, CancellationToken.None))?.Audio.AbsoluteUri);
        // A friend's message can hold anything here.
        Assert.Null(await finder.Find(Sample.Pick(PickKind.Song, "deezer-song-77?x=/../", "First Love", "宇多田ヒカル", ["a1"]), LyricsChoice.Any, CancellationToken.None));
        Assert.Null(await finder.Find(Sample.Pick(PickKind.Song, "deezer-song-77", "Another Song", "宇多田ヒカル", ["a1"]), LyricsChoice.Any, CancellationToken.None));
        Assert.DoesNotContain(web.Asked, address => address.Contains("x="));
    }

    private PreviewFinder Finder(FakeWeb web) { var http = new Http(web, clock); return new(http, new ArtistGuide(http, library, clock)); }
    private const string Linked = """[{"artist_mbid":"a1","rels":{"free streaming":"https://www.deezer.com/artist/9"}}]""";

    [Theory]
    [InlineData(PickKind.Song)]
    [InlineData(PickKind.Album)]
    public async Task MusicByTwoIsFoundUnderTheFirst(PickKind kind)
    {
        var web = new FakeWeb().Text("search/album?q=Mod%20Blues", """{"data":[{"id":5,"title":"Blues","artist":{"id":9,"name":"Mod"}}]}""").Text("album/5", """{"id":5,"title":"Blues","tracks":{"data":[{"title":"One","preview":"https://a.example/1.mp3"}]}}""")
            .Text("search?q=Mod%20Blues", """{"data":[{"id":6,"title":"Blues","preview":"https://a.example/2.mp3","artist":{"id":9,"name":"Mod"}}]}""");
        Assert.NotNull(await Finder(web).Find(Sample.Pick(kind, "x", "Blues", "Mod & Ram", ["a1", "a2"]) with { MainArtist = "Mod" }, LyricsChoice.Any, CancellationToken.None));
    }

    [Fact]
    public async Task AnArtistWrittenInAnotherScriptIsFoundByLink()
    {
        var web = new FakeWeb().Text("metadata/artist", Linked)
            .Text("search?q=Earthquake", """{"data":[{"id":6,"title":"Earthquake","preview":"https://a.example/no.mp3","artist":{"id":8,"name":"Other"}},{"id":7,"title":"Earthquake","preview":"https://a.example/yes.mp3","artist":{"id":9,"name":"Rona Kenan"}}]}""")
            .Text("artist/9/albums", """{"data":[{"id":5,"title":"Foreign"}]}""").Text("album/5", """{"id":5,"title":"Foreign","tracks":{"data":[{"title":"One","preview":"https://a.example/album.mp3"}]}}""");
        Assert.Equal("https://a.example/yes.mp3", (await Finder(web).Find(Sample.Pick(PickKind.Song, "x", "Earthquake", "רונה קינן", ["a1"]), LyricsChoice.Any, CancellationToken.None))?.Audio.AbsoluteUri);
        Assert.Equal("https://a.example/album.mp3", (await Finder(web).Find(Sample.Pick(PickKind.Album, "x", "Foreign", "רונה קינן", ["a1"]), LyricsChoice.Any, CancellationToken.None))?.Audio.AbsoluteUri);
        Assert.Null(await Finder(web).Find(Sample.Pick(PickKind.Song, "x", "Another", "רונה קינן", ["a1"]), LyricsChoice.Any, CancellationToken.None));
    }

    [Fact]
    public async Task AnArtistPlaysWheneverThereIsSomewhereToStart()
    {
        var web = new FakeWeb().Text("metadata/artist", Linked).Text("artist/9/top", """{"data":[{"id":1,"title":"Top","preview":"https://a.example/top.mp3","artist":{"id":9,"name":"Band"}}]}""");
        Assert.Equal("Top", (await Finder(web).Find(Sample.Pick(PickKind.Artist, "a1", "Band", "Band", ["a1"]), LyricsChoice.Any, CancellationToken.None))?.Title);
    }
}
