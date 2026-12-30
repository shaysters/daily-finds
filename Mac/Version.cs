namespace DailyFinds;

internal sealed partial class Services
{
    internal static Version Version { get; } = Version.Parse(NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString() ?? "0.0.0");

    // ---- What syncing needs from this system ----

    /// <summary>Runs something a moment later, where the windows run.</summary>
    internal static void Post(Action run) => NSApplication.SharedApplication.BeginInvokeOnMainThread(run);
    /// <summary>True while a box is open that could save what it showed.</summary>
    private static bool Unanswered => NSApplication.SharedApplication.ModalWindow != null;
    /// <summary>What Google knows the Mac app by. While this is empty, Google is not offered.</summary>
    private static GoogleApp? GoogleHere => GoogleApp.Of("");

    /// <summary>A number that belongs to this Mac.</summary>
    private static string Machine
    {
        get
        {
            byte[] id = new byte[16];
            long[] wait = [5, 0];
            return gethostuuid(id, wait) == 0 ? Convert.ToHexString(id) : System.Environment.MachineName;
        }
    }

    [System.Runtime.InteropServices.DllImport("/usr/lib/libSystem.dylib")] private static extern int gethostuuid(byte[] id, long[] wait);

    internal async Task<GitHubOffer?> CheckUpdate() => GitHubOffer.Mac(await Task.Run(() => http.Json(GitHubOffer.Address, closing.Token)), Version);
}
