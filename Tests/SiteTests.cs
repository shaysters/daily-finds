namespace DailyFinds;

public sealed class SiteTests : IDisposable
{
    private const string Artist = "b539e453-c4fe-47e3-8a07-8517eac74429";
    private readonly TempFolder folder = new();
    public void Dispose() => folder.Dispose();
    private static string Link(string type, string address, bool ended = false) => $$"""{"type":"{{type}}","ended":{{(ended ? "true" : "false")}},"url":{"resource":"{{address}}"} }""";

    [Fact]
    public async Task AnArtistsNamesAndPagesAreKept()
    {
        var clock = new FastClock();
        var web = new FakeWeb().Text("ws/2/artist/" + Artist, $$"""{"name":"周杰倫","sort-name":"Chou, Jay","aliases":[{"name":"주걸륜"}],"relations":[{{string.Join(",",
            Link("streaming", "https://www.melon.com/artist/1"), Link("purchase for download", "https://www.melon.com/artist/1"), Link("official homepage", "http://kotra.example/"),
            Link("free streaming", "https://music.yandex.com/artist/2"), Link("social network", "https://vk.ru/a"), Link("streaming", "https://small.example/x"), Link("discogs", "https://www.discogs.com/artist/3"),
            Link("streaming", "https://gone.example/", true), Link("streaming", "javascript:alert(1)"), Link("streaming", "file:///C:/a.exe"), Link("streaming", "https://a@b.example/"), Link("purchase for download", "https://open.qobuz.com/artist/1"))}}]}""");
        var more = (await new ArtistGuide(new Http(web, clock), new Library(folder.Path), clock).More(Artist, CancellationToken.None))!;
        Assert.Equal(["周杰倫", "Jay Chou", "주걸륜"], more.Names);
        Assert.Equal(["Home kotra.example", "Listen Melon", "Listen Yandex Music", "Listen small.example", "Shop Melon", "Shop Discogs"], more.Sites.Select(site => $"{site.Kind} {site.Name}"));
        int asked = web.Asked.Count;
        Assert.Equal(more.Names, (await new ArtistGuide(new Http(web, clock), new Library(folder.Path), clock).More(Artist, CancellationToken.None))!.Names);
        Assert.Equal(asked, web.Asked.Count);
        Assert.Empty(new Library(folder.Path).DamagedFiles);
    }

    private static readonly ArtistMore Pages = new(Artist, [], [new(SiteKind.Home, "kotra.example", "http://kotra.example/"), new(SiteKind.Listen, "Melon", "https://www.melon.com/1"),
        new(SiteKind.Listen, "Spotify", "https://open.spotify.com/artist/1"), new(SiteKind.Shop, "Melon", "https://www.melon.com/1"), new(SiteKind.Shop, "Discogs", "https://www.discogs.com/artist/3"), new(SiteKind.Shop, "Bandcamp", "https://a.bandcamp.com/")], default);

    [Fact]
    public void PhysicalCopiesAreOfferedForEverything()
    {
        foreach (var kind in Enum.GetValues<PickKind>())
        {
            var links = Shops.For(Sample.Pick(kind));
            foreach (string shop in new[] { "Bandcamp", "Amazon", "Discogs", "eBay" })
                Assert.Contains(links, link => link.Label.Contains(shop) && link.Label.Contains("vinyl"));
            Assert.DoesNotContain(links, link => link.Label.Contains("CDJapan"));
            Assert.All(links, link => Assert.Equal("https", link.Address.Scheme));
        }
        Assert.Contains(Shops.For(Sample.Pick(title: "光")  with { CountryCode = "JP" }), link => link.Label.Contains("CDJapan"));
        Assert.Contains(Shops.For(Sample.Pick(title: "ひかり")), link => link.Label.Contains("CDJapan"));
    }

    [Fact]
    public void TheArtistsOwnPagesComeFirst()
    {
        var links = Shops.For(Sample.Pick(PickKind.Artist), Pages);
        Assert.Equal(new PlatformLink(new("http://kotra.example/"), true, "Artist's own site, kotra.example", "Opened the artist's own site."), links[0]);
        Assert.Equal("https://a.bandcamp.com/", Assert.Single(links, link => link.Label.Contains("Bandcamp")).Address.AbsoluteUri);
        Assert.Equal("https://www.discogs.com/artist/3", Assert.Single(links, link => link.Label.Contains("Discogs")).Address.AbsoluteUri);
        Assert.Contains(links, link => link.Label == "Artist's page on Melon");
        // For an album, a search for that album is closer than the artist's page.
        Assert.Contains("search", Assert.Single(Shops.For(Sample.Pick(PickKind.Album), Pages), link => link.Label.Contains("Discogs")).Address.AbsoluteUri);
    }

    [Fact]
    public void OtherSitesAreListedAfterTheUsersOwn()
    {
        var pick = Sample.Pick(links: new() { ["Deezer"] = "https://www.deezer.com/track/1", ["Spotify"] = "https://open.spotify.com/track/1" });
        var choices = Choices.Default with { Platforms = ["Spotify"], DefaultPlatform = "Spotify" };
        Assert.Equal(["Open in Deezer", "Artist's page on Melon", "Artist's page on Spotify"], Platforms.Others(choices, pick, Pages).Select(link => link.Label));
        Assert.Equal(["Open in Deezer", "Open in Spotify"], Platforms.Others(Choices.Default, pick, null).Select(link => link.Label).Order());
    }
}
