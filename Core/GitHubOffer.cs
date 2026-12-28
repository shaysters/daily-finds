using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>A newer version on GitHub, for the versions that are downloaded and installed by hand. Each has tags of its own, so the Windows version never sees them.</summary>
public sealed record GitHubOffer(Version Version, string Notes, Uri Download)
{
    public static string Address => $"https://api.github.com/repos/{AppInfo.Repository}/releases?per_page=50";

    public static GitHubOffer? Android(JsonNode? releases, Version current) => Newest(releases, current, "android-v", ".apk");
    public static GitHubOffer? Mac(JsonNode? releases, Version current) => Newest(releases, current, "mac-v", ".zip");
    /// <param name="file">The ending of the kind of download this computer uses.</param>
    public static GitHubOffer? Linux(JsonNode? releases, Version current, string file) => Newest(releases, current, "linux-v", file);

    private static GitHubOffer? Newest(JsonNode? releases, Version current, string tag, string file) => releases.Rows()
        .Where(release => release.At("draft")?.ToString() != "true" && release.At("prerelease")?.ToString() != "true")
        .Select(release => Offer(release, tag, file)).OfType<GitHubOffer>().Where(offer => offer.Version > current).MaxBy(offer => offer.Version);

    private static GitHubOffer? Offer(JsonNode release, string start, string end)
    {
        if (release.Str("tag_name") is not { } tag || !tag.StartsWith(start, StringComparison.Ordinal) || !Version.TryParse(tag[start.Length..], out var version)) return null;
        string? file = release.Rows("assets").Select(asset => asset.Str("browser_download_url")).FirstOrDefault(address => address?.EndsWith(end, StringComparison.Ordinal) == true);
        return Uri.TryCreate(file, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps && address.Host == "github.com" && address.AbsolutePath.StartsWith($"/{AppInfo.Repository}/", StringComparison.Ordinal)
            ? new(version, release.Str("body") ?? "", address) : null;
    }
}
