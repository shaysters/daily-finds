namespace DailyFinds;

/// <summary>Where a pick can be bought. Paying always happens on the shop's own site.</summary>
public static class Shops
{
    public static IReadOnlyList<PlatformLink> For(Pick pick, ArtistMore? more = null)
    {
        // A slash would split the address on Qobuz.
        string words = Uri.EscapeDataString((pick.Kind == PickKind.Artist ? pick.ArtistName : $"{pick.ArtistName} {pick.Title}").Replace('/', ' '));
        var (type, plural, release) = pick.Kind switch { PickKind.Song => ("t", "tracks", "tracks"), PickKind.Album => ("a", "albums", "releases"), _ => ("b", "artists", "artists") };
        bool artist = pick.Kind == PickKind.Artist;
        var sites = more?.Sites ?? [];
        // Bought there, the most reaches the artist.
        var links = sites.Where(site => site.Kind == SiteKind.Home).Take(3).Select(site => Go(site, $"Artist's own site, {site.Name}")).OfType<PlatformLink>().ToList();
        links.Add(With(Page(pick, "Bandcamp") ?? Of("Bandcamp") ?? Search("Bandcamp", $"https://bandcamp.com/search?q={words}&item_type={type}"), "downloads, and often CDs, vinyl or cassettes"));
        // Its other addresses are the streaming player, where nothing is sold.
        links.Add(With(Page(pick, "Qobuz") is { Address.Host: "www.qobuz.com" } page ? page : Of("Qobuz") ?? Search("Qobuz", $"https://www.qobuz.com/us-en/search/{plural}/{words}"), "downloads"));
        // The iTunes Store has no search page on the web.
        if ((Page(pick, "Apple Music") ?? OnApple()) is { } apple) links.Add(With(apple, "with a button for the iTunes Store"));
        links.Add(With(Search("Amazon", $"https://www.amazon.com/s?k={words}&i=digital-music"), "downloads"));
        links.Add(With(Of("Beatport") ?? Search("Beatport", $"https://www.beatport.com/search/{release}?q={words}"), "downloads of dance and electronic music"));
        links.Add(With(Search("Amazon", $"https://www.amazon.com/s?k={words}&i=popular"), "CDs and vinyl"));
        links.Add(With(Of("Discogs") ?? Search("Discogs", $"https://www.discogs.com/search/?q={words}&type={(artist ? "artist" : "release")}"), "CDs, vinyl and cassettes, new and used"));
        links.Add(With(Search("eBay", $"https://www.ebay.com/sch/i.html?_nkw={words}&_sacat=11233"), "CDs, vinyl and cassettes, new and used"));
        if (pick.CountryCode?.StartsWith("JP", StringComparison.Ordinal) == true || Itunes.Home(pick.Title + pick.ArtistName) == "JP") links.Add(With(Search("CDJapan", $"https://www.cdjapan.co.jp/searchuni?q={words}"), "CDs and vinyl from Japan"));
        string[] listed = ["Bandcamp", "Qobuz", "Apple Music", "Beatport", "Discogs"];
        links.AddRange(sites.Where(site => site.Kind == SiteKind.Shop && !listed.Contains(site.Name)).Take(8).Select(site => Go(site, "Artist's page on " + site.Name)).OfType<PlatformLink>());
        return links;

        PlatformLink? OnApple() => artist && sites.FirstOrDefault(site => site.Name == "Apple Music") is { } known ? Go(known, "Artist page on Apple Music") : null;

        // For a song or album, a search for it is closer than the page of the artist.
        PlatformLink? Of(string shop) => artist && sites.FirstOrDefault(site => site.Kind == SiteKind.Shop && site.Name == shop) is { } known ? Go(known, "Artist page on " + shop) : null;
    }

    private static PlatformLink? Go(Site site, string label) => Sites.Page(site.Address) is { } page ? new(page, true, label) : null;
    private static PlatformLink With(PlatformLink link, string what) => link with { Label = $"{link.Label}, {what}" };

    private static PlatformLink Search(string shop, string address) => new(new(address), false, "Search " + shop);

    private static PlatformLink? Page(Pick pick, string shop) =>
        pick.Links.TryGetValue(shop, out string? address) && Platforms.Of(address) == shop ? new(new(address), true, $"{pick.Kind} page on {shop}") : null;
}
