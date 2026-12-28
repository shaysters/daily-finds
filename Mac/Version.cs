namespace DailyFinds;

internal sealed partial class Services
{
    internal static Version Version { get; } = Version.Parse(NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString() ?? "0.0.0");
    internal async Task<GitHubOffer?> CheckUpdate() => GitHubOffer.Mac(await Task.Run(() => http.Json(GitHubOffer.Address, closing.Token)), Version);
}
