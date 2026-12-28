namespace DailyFinds;

public enum AppearanceMode { System, Light, Dark }

public static class AppInfo
{
    // Everything the user sees reads the name from here.
    public const string Name = "Daily Finds";
    /// <summary>Where new versions are published on GitHub, as "owner/name". Empty until then, and nothing is asked while it is.</summary>
    public const string Repository = "shaysters/daily-finds";
    public static readonly Uri Donate = new("https://www.paypal.com/paypalme/shaysters");
    public const string DonateText = "Donate", TipText = "Tip jar", DonateOpened = "Opened the donation page on PayPal in your browser.";
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version!.ToString(3);
    public static string About => AboutVersion(Version, "\nUpdates use his Onj Signed Updater.");
    public static string AboutVersion(string version, string more = "") => $"""
        {Name} {version}
        A song, an artist and an album to discover each day.

        Built on StreamSift by Andre Louis, used under the MIT License.{more}
        Music details come from ListenBrainz, MusicBrainz, Wikidata and Wikipedia.
        Previews and lyrics labels come from Deezer and Apple.
        AI warnings come from MusicBrainz and Soul Over AI (CC BY 4.0).
        """;
}
