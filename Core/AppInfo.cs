namespace DailyFinds;

public enum AppearanceMode { System, Light, Dark }

public static class AppInfo
{
    // Everything the user sees reads the name from here.
    public const string Name = "Daily Finds";
    /// <summary>Where new versions are published on GitHub, as "owner/name". Empty until then, and nothing is asked while it is.</summary>
    public const string Repository = "shaysters/daily-finds";
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version!.ToString(3);
    public static string About => $"""
        {Name} {Version}
        A song, an artist and an album to discover each day.

        Built on StreamSift by Andre Louis, used under the MIT License.
        Updates use his Onj Signed Updater.
        Music details come from ListenBrainz, MusicBrainz, Wikidata and Wikipedia.
        Previews and lyrics labels come from Deezer and Apple.
        AI warnings come from MusicBrainz and Soul Over AI (CC BY 4.0).
        """;
}
