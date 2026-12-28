namespace DailyFinds;

public sealed class AlphabetTests : IDisposable
{
    private const string Id = "9e43f449-dc34-4e60-ac60-a9ecd21529f8", Artist = "b539e453-c4fe-47e3-8a07-8517eac74429";
    private readonly TempFolder folder = new();
    private readonly FastClock clock = new();
    public void Dispose() => folder.Dispose();
    private PreviewFinder Finder(FakeWeb web) { var http = new Http(web, clock); return new(http, new ArtistGuide(http, new Library(folder.Path), clock)); }
    private static Task<PreviewHit?> Find(PreviewFinder finder, Pick pick) => finder.Find(pick, LyricsChoice.Any, CancellationToken.None);

    [Theory]
    [InlineData("周杰倫", "周杰伦")]
    [InlineData("葉惠美", "叶惠美")]
    [InlineData("ジェイ", "じぇい")]
    [InlineData("ﾊﾅ", "ハナ")]
    [InlineData("방탄소년단", "방탄소년단")]
    [InlineData("ΧΑΡΙΣ", "Χάρις")]
    [InlineData("BARIŞ MANÇO", "Barış Manço")]
    [InlineData("Ёлка", "елка")]
    [InlineData("أم كلثوم", "ام كلثوم")]
    [InlineData("فيروزة", "فیروزه")]
    [InlineData("Łona", "Lona")]
    [InlineData("Mø", "MO")]
    [InlineData("Straße", "STRASSE")]
    public void SpellingsOfOneNameAreTheSame(string left, string right) => Assert.True(Names.Same(left, right));

    [Theory]
    [InlineData("光", "晴天")]
    [InlineData("Кино", "Кіно!а")]
    [InlineData("गाना", "गाने")]
    [InlineData("방탄", "소년")]
    [InlineData("فيروز", "فيرو")]
    public void DifferentNamesStayDifferent(string left, string right) => Assert.False(Names.Same(left, right));

    private static FakeWeb Hikaru() => new FakeWeb()
        .Text("ws/2/recording/" + Id, """{"title":"光","isrcs":["JPTO00200031"],"aliases":[{"name":"Hikari"}],"artist-credit":[{"name":"宇多田ヒカル","artist":{"id":"b1","name":"宇多田ヒカル","sort-name":"Utada, Hikaru","aliases":[{"name":"Utada"}]}}]}""");

    [Fact]
    public async Task ASongIsFoundByItsCodeUnderAnotherSpelling()
    {
        var web = Hikaru().Text("track/isrc:JPTO00200031", """{"id":7,"title":"Hikari","preview":"https://a.example/1.mp3","artist":{"id":9,"name":"Hikaru Utada"}}""");
        Assert.Equal("Hikari", (await Find(Finder(web), Sample.Pick(PickKind.Song, Id, "光", "宇多田ヒカル", [Artist])))?.Title);
    }

    [Fact]
    public async Task ASongIsFoundByItsOtherNames()
    {
        var web = Hikaru().Text("search?q=Hikaru%20Utada%20Hikari", """{"data":[{"id":6,"title":"Hikari","preview":"https://a.example/no.mp3","artist":{"id":8,"name":"Someone"}},{"id":7,"title":"Hikari","preview":"https://a.example/yes.mp3","artist":{"id":9,"name":"Hikaru Utada"}}]}""");
        Assert.Equal("https://a.example/yes.mp3", (await Find(Finder(web), Sample.Pick(PickKind.Song, Id, "光", "宇多田ヒカル", [Artist])))?.Audio.AbsoluteUri);
    }

    [Fact]
    public async Task AnAlbumIsFoundByItsOtherNames()
    {
        var web = new FakeWeb().Text("ws/2/release-group/" + Id, """{"title":"葉惠美","aliases":[],"releases":[{"title":"Yeh Hui-Mei"}],"artist-credit":[{"name":"周杰倫","artist":{"id":"b1","name":"周杰倫","sort-name":"Chou, Jay","aliases":[]}}]}""")
            .Text("search/album?q=Jay%20Chou%20Yeh%20Hui-Mei", """{"data":[{"id":5,"title":"Yeh Hui Mei","artist":{"id":9,"name":"Jay Chou"}}]}""")
            .Text("album/5", """{"id":5,"title":"Yeh Hui Mei","tracks":{"data":[{"title":"Sunny Day","preview":"https://a.example/1.mp3"}]}}""");
        Assert.Equal("Sunny Day", (await Find(Finder(web), Sample.Pick(PickKind.Album, Id, "葉惠美", "周杰倫", [Artist])))?.Title);
    }

    [Fact]
    public async Task AnArtistIsFoundThroughASongUnderAnotherName()
    {
        var web = new FakeWeb().Text("ws/2/artist/" + Artist, """{"name":"فيروز","sort-name":"Fairuz","aliases":[{"name":"Fayrouz"}]}""")
            .Text("search?q=Fairuz%20Nassam", """{"data":[{"id":7,"title":"Nassam","artist":{"id":9,"name":"Fairuz"}}]}""")
            .Text("artist/9/top", """{"data":[{"id":1,"title":"Top","preview":"https://a.example/top.mp3","artist":{"id":9,"name":"Fairuz"}}]}""");
        Assert.Equal("Top", (await Find(Finder(web), Sample.Pick(PickKind.Artist, Artist, "فيروز", "فيروز", [Artist]) with { StartWith = "Nassam" }))?.Title);
    }

    [Fact]
    public async Task AppleIsAlsoAskedInTheMusicsOwnCountry()
    {
        var web = new FakeWeb().Text("country=JP", """{"results":[{"trackName":"光","artistName":"宇多田ヒカル","previewUrl":"https://a.example/jp.m4a"}]}""");
        Assert.NotNull(await Find(Finder(web), Sample.Pick(PickKind.Song, "x", "光", "宇多田ヒカル", [])));
        Assert.DoesNotContain(web.Asked, address => address.Contains("country=US"));
        web = new FakeWeb().Text("country=GH", """{"results":[{"trackName":"Song","artistName":"Artist","previewUrl":"https://a.example/gh.m4a"}]}""");
        Assert.NotNull(await Find(Finder(web), Sample.Pick(PickKind.Song, "x", "Song", "Artist", []) with { CountryCode = "GH" }));
    }

    [Fact]
    public async Task ACodeIsTrustedAcrossAlphabetsButNotForAnotherName()
    {
        const string answer = """{"id":7,"title":"Hikari","link":"https://www.deezer.com/track/7","explicit_content_lyrics":0,"artist":{"id":9,"name":"Hikaru Utada"}}""";
        async Task<Explicitness> Label(string title, string artist) =>
            (await new MusicService(new Http(new FakeWeb().Text("track/isrc:JP1", answer), clock)).Details(PickKind.Song, title, artist, "JP1", CancellationToken.None)).Explicitness;
        Assert.Equal(Explicitness.No, await Label("光", "宇多田ヒカル"));
        Assert.Equal(Explicitness.Unknown, await Label("Another Song", "Somebody"));
    }
}
