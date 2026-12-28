using System.Runtime.InteropServices;

namespace DailyFinds;

internal sealed partial class Services
{
    internal static Version Version { get; } = Version.Parse(typeof(Services).Assembly.GetName().Version!.ToString(3));

    /// <summary>The package for Debian and Ubuntu puts the app here. Otherwise it came from the archive.</summary>
    internal static bool FromPackage => AppContext.BaseDirectory.StartsWith("/usr/", StringComparison.Ordinal);
    internal async Task<GitHubOffer?> CheckUpdate() => GitHubOffer.Linux(await Task.Run(() => http.Json(GitHubOffer.Address, closing.Token)), Version, RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64", FromPackage ? ".deb" : ".tar.gz");
}
