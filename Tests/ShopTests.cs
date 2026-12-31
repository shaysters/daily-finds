namespace DailyFinds;

public class ShopTests
{
    private static PlatformLink Find(Pick pick, string shop) => Shops.For(pick).First(link => link.Label.Contains(shop));

    [Theory]
    [InlineData(PickKind.Song, "Song page on Bandcamp")]
    [InlineData(PickKind.Album, "Album page on Bandcamp")]
    [InlineData(PickKind.Artist, "Artist page on Bandcamp")]
    public void AKnownPageIsOpenedItself(PickKind kind, string label)
    {
        const string page = "https://visioneternel.bandcamp.com/track/love-within-narcosis";
        Assert.Equal(new PlatformLink(new(page), true, label + ", downloads, and often CDs, vinyl or cassettes", $"Opened the {char.ToLowerInvariant(label[0])}{label[1..]}. Nothing is bought until you pay there."), Find(Sample.Pick(kind, links: new() { ["Bandcamp"] = page }), "Bandcamp"));
    }

    [Theory]
    [InlineData(PickKind.Song, "item_type=t", "/tracks/", "/tracks?")]
    [InlineData(PickKind.Album, "item_type=a", "/albums/", "/releases?")]
    [InlineData(PickKind.Artist, "item_type=b", "/artists/", "/artists?")]
    public void OtherwiseOnlyThatKindIsSearched(PickKind kind, string bandcamp, string qobuz, string beatport)
    {
        var pick = Sample.Pick(kind, title: "Title", artist: "Artist");
        Assert.Equal(["Search Bandcamp", "Search Qobuz", "Search Amazon", "Search Beatport", "Search Amazon", "Search Discogs", "Search eBay"], Shops.For(pick).Select(link => link.Label.Split(',')[0]));
        Assert.All(Shops.For(pick), link => Assert.False(link.Exact));
        Assert.EndsWith(bandcamp, Find(pick, "Bandcamp").Address.AbsoluteUri);
        Assert.Contains(qobuz, Find(pick, "Qobuz").Address.AbsoluteUri);
        Assert.Contains(beatport, Find(pick, "Beatport").Address.AbsoluteUri);
        Assert.Equal(kind != PickKind.Artist, Find(pick, "Qobuz").Address.AbsoluteUri.Contains("Title"));
    }

    [Fact]
    public void ItunesIsOnlyOfferedWithItsPage()
    {
        const string page = "https://music.apple.com/us/album/a/1?i=2";
        var link = Find(Sample.Pick(links: new() { ["Apple Music"] = page }), "iTunes");
        Assert.Equal(new PlatformLink(new(page), true, "Song page on Apple Music, with a button for the iTunes Store", "Opened the song page on Apple Music. Nothing is bought until you pay there."), link);
    }

    [Theory]
    [InlineData("https://open.qobuz.com/track/1")]
    [InlineData("https://play.qobuz.com/track/1")]
    [InlineData("http://www.qobuz.com/track/1")]
    [InlineData("https://www.qobuz.com.evil.example/1")]
    public void AStreamingPlayerOrUnsafePageIsNotAShop(string address) =>
        Assert.False(Find(Sample.Pick(links: new() { ["Qobuz"] = address }), "Qobuz").Exact);

    [Theory]
    [InlineData("AC/DC", "AC DC")]
    [InlineData("Simon & Garfunkel", "Simon & Garfunkel")]
    [InlineData("C#", "C#")]
    [InlineData("椎名林檎", "椎名林檎")]
    [InlineData("50% + ? 100", "50% + ? 100")]
    public void NamesSurviveEveryShopSearch(string title, string words)
    {
        var links = Shops.For(Sample.Pick(title: title, artist: "Björk"));
        Assert.Equal(7, links.Count(link => !link.Label.Contains("CDJapan")));
        Assert.All(links, link =>
        {
            Assert.Equal(("https", ""), (link.Address.Scheme, link.Address.Fragment));
            Assert.Contains($"Björk {words}", Uri.UnescapeDataString(link.Address.AbsoluteUri));
        });
    }

    [Theory]
    [InlineData("DE", "jpc", "https://www.jpc.de/s/Artist%20Title?lang=en")]
    [InlineData("AT", "jpc", "https://www.jpc.de/s/Artist%20Title?lang=en")]
    [InlineData("DE-BY", "jpc", "https://www.jpc.de/s/Artist%20Title?lang=en")]
    public void SomeCountriesHaveTheirOwnShop(string country, string shop, string address)
    {
        var link = Find(Sample.Pick() with { CountryCode = country }, shop);
        Assert.Equal((address, false), (link.Address.AbsoluteUri, link.Exact));
        Assert.DoesNotContain(Shops.For(Sample.Pick() with { CountryCode = "FR" }), other => other.Label.Contains(shop));
    }

    /// <summary>Left out on purpose: too many buyers rate it badly.</summary>
    [Fact]
    public void Ktown4uIsNotOffered() => Assert.DoesNotContain(Shops.For(Sample.Pick(artist: "아이유") with { CountryCode = "KR" }), link => link.Address.Host.Contains("ktown4u"));

    [Theory]
    [InlineData("opera", "https://www.prestomusic.com/classical/search?search_query=Artist%20Title")]
    [InlineData("free jazz", "https://www.prestomusic.com/jazz/search?search_query=Artist%20Title")]
    [InlineData("samba", null)]
    public void ClassicalAndJazzHaveTheirOwnShop(string genre, string? address) => Assert.Equal(address,
        Shops.For(Sample.Pick(genre: GenreCatalogue.Load().Find(genre)!.Id)).FirstOrDefault(link => link.Label.Contains("Presto"))?.Address.AbsoluteUri);

    [Theory]
    [InlineData("https://www.junodownload.com/artists/A/releases/")]
    [InlineData("http://junodownload.com/artists/A/")]
    [InlineData("https://us.napster.com/artist/a")]
    public void PlacesThatClosedAreNeverOffered(string address)
    {
        // Also when it was saved before they closed.
        var more = new ArtistMore("a", [], [new(SiteKind.Shop, "Closed", address), new(SiteKind.Listen, "Closed", address), new(SiteKind.Shop, "Juno Records", "https://www.juno.co.uk/artists/A/")], default);
        var links = Shops.For(Sample.Pick(PickKind.Artist), more);
        Assert.DoesNotContain(links, link => link.Label.Contains("Closed"));
        Assert.Contains(links, link => link.Label.Contains("Juno Records"));
        Assert.Null(Sites.Page(address));
    }
}
