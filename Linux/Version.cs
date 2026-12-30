using System.Runtime.InteropServices;

namespace DailyFinds;

internal sealed partial class Services
{
    internal static Version Version { get; } = Version.Parse(typeof(Services).Assembly.GetName().Version!.ToString(3));

    /// <summary>The package for Debian and Ubuntu puts the app here. Otherwise it came from the archive.</summary>
    internal static bool FromPackage => AppContext.BaseDirectory.StartsWith("/usr/", StringComparison.Ordinal);

    // ---- What syncing needs from this system ----

    /// <summary>Runs something a moment later, where the windows run.</summary>
    internal static void Post(Action run) => Application.Invoke((_, _) => run());
    /// <summary>True while a box is open that could save what it showed.</summary>
    private static bool Unanswered => Ui.Box != null;
    private static GoogleApp? GoogleHere => GoogleApp.BuiltIn();

    /// <summary>A number that every Linux system makes for itself.</summary>
    private static string Machine
    {
        get
        {
            foreach (string file in (string[])["/etc/machine-id", "/var/lib/dbus/machine-id"])
                try { if (File.ReadAllText(file).Trim() is { Length: > 0 } id) return id; } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return System.Environment.MachineName;
        }
    }

    internal async Task<GitHubOffer?> CheckUpdate() => GitHubOffer.Linux(await Task.Run(() => http.Json(GitHubOffer.Address, closing.Token)), Version, RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64", FromPackage ? ".deb" : ".tar.gz");
}
