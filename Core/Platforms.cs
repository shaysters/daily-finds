namespace DailyFinds;

public static partial class Platforms
{
    /// <summary>The platform a web address belongs to, or null. Only secure addresses count.</summary>
    public static string? Of(string? address)
    {
        if (Sites.Page(address) is not { } uri || uri.Scheme != Uri.UriSchemeHttps) return null;
        string host = uri.IdnHost.ToLowerInvariant();
        bool Is(string domain) => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
        return host switch
        {
            "open.spotify.com" => "Spotify",
            "music.apple.com" or "itunes.apple.com" => "Apple Music",
            "music.youtube.com" => "YouTube Music",
            _ when Is("youtube.com") || host == "youtu.be" => "YouTube",
            _ when Is("deezer.com") => "Deezer",
            _ when Is("tidal.com") => "Tidal",
            _ when host.StartsWith("music.amazon.", StringComparison.Ordinal) => "Amazon Music",
            _ when Is("qobuz.com") => "Qobuz",
            _ when Is("bandcamp.com") => "Bandcamp",
            _ when Is("soundcloud.com") => "SoundCloud",
            _ => null
        };
    }

    internal static Dictionary<string, string> Links(IEnumerable<string?> addresses)
    {
        var links = new Dictionary<string, string>();
        foreach (string? address in addresses)
            if (Of(address) is { } platform) links.TryAdd(platform, address!);
        return links;
    }
}

/// <param name="Exact">False when the address is only a search for the pick.</param>
public sealed record PlatformLink(Uri Address, bool Exact, string Label);

public static partial class Platforms
{
    private static readonly (string Name, string Search)[] Searches =
    [
        ("Spotify", "https://open.spotify.com/search/"),
        ("Apple Music", "https://music.apple.com/us/search?term="),
        ("YouTube", "https://www.youtube.com/results?search_query="),
        ("YouTube Music", "https://music.youtube.com/search?q="),
        ("Deezer", "https://www.deezer.com/search/"),
        ("Tidal", "https://listen.tidal.com/search?q="),
        ("Amazon Music", "https://music.amazon.com/search/"),
        ("Qobuz", "https://www.qobuz.com/us-en/search?q="),
        ("Bandcamp", "https://bandcamp.com/search?q="),
        ("SoundCloud", "https://soundcloud.com/search?q=")
    ];

    public static IReadOnlyList<string> Names { get; } = [.. Searches.Select(platform => platform.Name)];

    // Where a whole song usually plays without an account.
    private static readonly string[] Free = ["YouTube", "YouTube Music", "Bandcamp", "SoundCloud"];

    /// <summary>Where to go for the full music: a platform whose exact page is known, the user's own first, or else a search on their main one.</summary>
    public static string Full(Choices choices, Pick pick) =>
        choices.Platforms.Prepend(choices.DefaultPlatform).Concat(Free).Concat(Names).FirstOrDefault(platform => For(platform, pick).Exact) ?? choices.DefaultPlatform;

    /// <summary>For an artist, with the pages that are known elsewhere added to the pick's own links.</summary>
    public static Pick With(Pick pick, ArtistMore? more)
    {
        if (pick.Kind != PickKind.Artist || more == null) return pick;
        var links = new Dictionary<string, string>(pick.Links);
        foreach (var site in more.Sites) if (Of(site.Address) == site.Name) links.TryAdd(site.Name, site.Address);
        return pick with { Links = links };
    }

    public static IReadOnlyList<PlatformLink> Others(Choices choices, Pick pick, ArtistMore? more)
    {
        // A song or album that is known elsewhere, then where else the artist is.
        var here = Names.Where(name => !choices.Platforms.Contains(name)).Select(name => For(name, pick)).Where(link => link.Exact);
        var artist = (more?.Sites ?? []).Where(site => site.Kind == SiteKind.Listen && !(pick.Kind == PickKind.Artist && Names.Contains(site.Name) && For(site.Name, pick).Exact))
            .Select(site => Sites.Page(site.Address) is { } page ? new PlatformLink(page, true, "Artist's page on " + site.Name) : null).OfType<PlatformLink>();
        return [.. here, .. artist.Take(MostArtistPages)];
    }

    private const int MostArtistPages = 15;

    public static PlatformLink For(string platform, Pick pick)
    {
        if (pick.Links.TryGetValue(platform, out string? exact) && Of(exact) == platform) return new(new(exact), true, "Open in " + platform);
        string words = pick.Kind == PickKind.Artist ? pick.ArtistName : $"{pick.ArtistName} {pick.Title}";
        return new(new(Searches.First(row => row.Name == platform).Search + Uri.EscapeDataString(words)), false, "Search " + platform);
    }
}
