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
}
