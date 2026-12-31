using System.Text.Json.Nodes;

namespace DailyFinds;

public enum SiteKind { Home, Listen, Shop }

/// <summary>A page of an artist on some site, as listed by MusicBrainz.</summary>
public sealed record Site(SiteKind Kind, string Name, string Address);

/// <summary>Every way an artist's name is written, and where they can be found. Ai is null when it was saved before that was checked. Names holds the most useful ones in Latin letters first.</summary>
public sealed record ArtistMore(string Id, IReadOnlyList<string> Names, IReadOnlyList<Site> Sites, DateOnly Checked, AiLevel? Ai = null);

public static class Sites
{
    private const int Most = 30;

    // Juno Download closed in June 2026, and Napster has had no music since January 2026. Saved links to them can still be around.
    private static readonly string[] Closed = ["junodownload.com", "napster.com"];

    // Any other site goes by its own address.
    private static readonly (string Domain, string Name)[] Known =
    [
        ("music.yandex.ru", "Yandex Music"), ("music.yandex.com", "Yandex Music"), ("vk.com", "VK"), ("vk.ru", "VK"), ("zvuk.com", "Zvuk"), ("music.163.com", "NetEase Cloud Music"),
        ("y.qq.com", "QQ Music"), ("kugou.com", "KuGou"), ("kuwo.cn", "Kuwo"), ("kkbox.com", "KKBOX"), ("joox.com", "JOOX"), ("melon.com", "Melon"), ("music.bugs.co.kr", "Bugs"),
        ("genie.co.kr", "Genie"), ("vibe.naver.com", "Naver Vibe"), ("music-flo.com", "FLO"), ("mora.jp", "mora"), ("recochoku.jp", "RecoChoku"), ("ototoy.jp", "OTOTOY"),
        ("music.line.me", "LINE Music"), ("awa.fm", "AWA"), ("anghami.com", "Anghami"), ("boomplay.com", "Boomplay"), ("audiomack.com", "Audiomack"), ("jiosaavn.com", "JioSaavn"),
        ("gaana.com", "Gaana"), ("zingmp3.vn", "Zing MP3"), ("discogs.com", "Discogs"), ("beatport.com", "Beatport"),
        ("juno.co.uk", "Juno Records"), ("cdjapan.co.jp", "CDJapan"), ("archive.org", "Internet Archive"), ("jamendo.com", "Jamendo"), ("nicovideo.jp", "Niconico"), ("bilibili.com", "Bilibili")
    ];

    internal static IReadOnlyList<Site> Read(IEnumerable<JsonNode> links) =>
        [.. links.Where(link => link.At("ended")?.ToString() != "true").Select(link => Make(link.Str("type"), link.Str("url", "resource"))).OfType<Site>()
            .DistinctBy(site => (site.Kind, site.Name)).OrderBy(site => site.Kind).Take(Most)];

    private static Site? Make(string? type, string? address)
    {
        SiteKind? kind = type switch
        {
            "official homepage" => SiteKind.Home,
            "free streaming" or "streaming" or "youtube" or "youtube music" or "soundcloud" or "download for free" => SiteKind.Listen,
            "purchase for mail-order" or "purchase for download" or "bandcamp" or "discogs" => SiteKind.Shop,
            _ => null
        };
        if (kind == null || Page(address) is not { } page) return null;
        string host = page.IdnHost.ToLowerInvariant();
        // Players, where nothing is sold, and the old iTunes addresses.
        if (kind == SiteKind.Shop && host is "open.qobuz.com" or "play.qobuz.com" or "itunes.apple.com") return null;
        return new(kind.Value, Platforms.Of(address) ?? Known.FirstOrDefault(site => Under(host, site.Domain)).Name
            ?? (host.StartsWith("www.", StringComparison.Ordinal) ? page.Host[4..] : page.Host), page.AbsoluteUri);
    }

    private static bool Under(string host, string domain) => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);

    /// <summary>Only web pages may be opened, and none with a sign-in hidden in its address. Many artists' own sites are still without https.</summary>
    public static Uri? Page(string? address)
    {
        try
        {
            return Uri.TryCreate(address, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp)
                && page.UserInfo.Length == 0 && page.IsDefaultPort && page.IdnHost.Length > 0 && !Closed.Any(site => Under(page.IdnHost.ToLowerInvariant(), site)) ? page : null;
        }
        // Some addresses are only found to be impossible when their name is worked out.
        catch (UriFormatException) { return null; }
    }
}
