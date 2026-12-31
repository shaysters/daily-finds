namespace DailyFinds;

public enum AppearanceMode { System, Light, Dark }

public static class AppInfo
{
    // Everything the user sees reads the name from here.
    public const string Name = "Daily Finds";
    /// <summary>Where new versions are published on GitHub, as "owner/name". Empty until then, and nothing is asked while it is.</summary>
    public const string Repository = "shaysters/daily-finds";
    public static readonly Uri Donate = new("https://www.paypal.com/paypalme/shaysters");
    public static readonly Uri Privacy = new("https://shaysters.github.io/daily-finds/privacy.html");
    public static string DonateText => Words.Of("Donate");
    public static string TipText => Words.Of("Tip jar");
    public static string DonateOpened => Words.Of("Opened the donation page on PayPal in your browser.");
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version!.ToString(3);
    public static string About => AboutVersion(Version, "\n" + Words.Of("Updates use his Onj Signed Updater."));
    public static string AboutVersion(string version, string more = "") => $"""
        {Name} {version}
        {Words.Of("A song, an artist and an album to discover each day.")}

        {Words.Of("Built on StreamSift by Andre Louis, used under the MIT License.")}{more}
        {Words.Of("Music details come from ListenBrainz, MusicBrainz, Wikidata and Wikipedia.")}
        {Words.Of("Previews and lyrics labels come from Deezer and Apple.")}
        {Words.Of("AI warnings come from MusicBrainz and Soul Over AI (CC BY 4.0).")}{(Words.Now.Translator == "" ? "" : "\n" + Words.Of("Translated into {language} by {name}.", Words.Now.Name, Words.Now.Translator))}
        """;
}
