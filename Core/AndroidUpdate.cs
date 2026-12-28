using System.Text.Json.Nodes;

namespace DailyFinds;

public sealed record AndroidOffer(Version Version, string Notes, Uri Download);

/// <summary>Newer Android versions on GitHub. They have tags of their own, so the Windows version never sees them. Android itself refuses an update that was not signed with the same key.</summary>
public static class AndroidUpdate
{
    private const string Tag = "android-v";
    public static string Address => $"https://api.github.com/repos/{AppInfo.Repository}/releases?per_page=50";

    public static AndroidOffer? Newest(JsonNode? releases, Version current) => releases.Rows()
        .Where(release => release.At("draft")?.ToString() != "true" && release.At("prerelease")?.ToString() != "true")
        .Select(Offer).OfType<AndroidOffer>().Where(offer => offer.Version > current).MaxBy(offer => offer.Version);

    private static AndroidOffer? Offer(JsonNode release)
    {
        if (release.Str("tag_name") is not { } tag || !tag.StartsWith(Tag, StringComparison.Ordinal) || !Version.TryParse(tag[Tag.Length..], out var version)) return null;
        string? file = release.Rows("assets").Select(asset => asset.Str("browser_download_url")).FirstOrDefault(address => address?.EndsWith(".apk", StringComparison.Ordinal) == true);
        return Uri.TryCreate(file, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps && address.Host == "github.com" && address.AbsolutePath.StartsWith($"/{AppInfo.Repository}/", StringComparison.Ordinal)
            ? new(version, release.Str("body") ?? "", address) : null;
    }
}
