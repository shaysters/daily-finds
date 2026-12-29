namespace DailyFinds;

/// <summary>The words of the settings, the same in every version. An &amp; marks the key on Windows.</summary>
public static class SettingsText
{
    public const string StartsNext = "Changes start with your next new picks. Today's picks stay as they are.";
    public const string OnThisDay = "On this day: an old album that came out on the same &date";
    public const string AiNote = "Warnings come from community lists, MusicBrainz and Soul Over AI. They can be wrong, and some AI music has no warning.";
    public const string LyricsNote = "With an \"only\" choice, music with no label is left out. Labels come from Deezer and Apple and can be wrong.";
    public const string SurpriseNote = "On a surprise day, every pick comes from genres you did not choose. If every genre is ticked, there is nothing left to surprise you with.";
    public const string CountryNote = "Some countries have regions under them. A country covers the music of all its regions, so to hear only a region, tick it without its country. Local artists often have no genre listed, so they mostly come up when every genre is ticked. The language is the one the song or album is titled in. Well known leaves local artists out. Radio hits only come from US charts, so these choices do not apply to them.";
    public const string Local = "Include &local artists, little known outside their area", Native = "Only music in the country's own lan&guages";
    public const string Collaborations = "Also when they are a &guest or collaborator", Subgenres = "Also its s&ubgenres", ListedUnder = "Also music found through &other genres that is listed under it";

    public static IReadOnlyList<(Popularity Value, string Text)> Popularities { get; } =
    [
        (Popularity.Balanced, "&Balanced: anything at all"), (Popularity.HiddenGems, "&Hidden gems: music few people play"),
        (Popularity.WellKnown, "&Well known: music many people play"), (Popularity.RadioHits, "&Radio hits: songs from the yearly US charts")
    ];
    public static IReadOnlyList<(LyricsChoice Value, string Text)> Lyrics { get; } =
        [(LyricsChoice.Any, "&Any songs"), (LyricsChoice.NonExplicitOnly, "&Non-explicit songs only"), (LyricsChoice.ExplicitOnly, "&Explicit songs only")];
    public static IReadOnlyList<(AiChoice Value, string Text)> Ai { get; } =
        [(AiChoice.Warn, "&Include them, with a warning before the name"), (AiChoice.LeaveOut, "&Leave them out, also when it is not certain")];
    public const string FreeTitle = "Free-to-use music";
    public const string FreeNote = "Free music comes from the Internet Archive, and you can play whole songs in the app. Its country, popularity and lyrics are not known. So mixed in, it only comes with every country, any language, any songs, and balanced or hidden gems. Only free music needs any songs under Lyrics, and does not follow your country and popularity choices. Its AI warnings come only from what the uploader wrote. \"On this day\" stays as it is.";
    public static IReadOnlyList<(FreeChoice Value, string Text)> Free { get; } =
        [(FreeChoice.LeaveOut, "Leave it ou&t"), (FreeChoice.MixIn, "Mi&x it in now and then"), (FreeChoice.Only, "Only &free music")];
    public const string ClosingTitle = "When I close the window, with the notification on";
    public static IReadOnlyList<(OnClose Value, string Text)> Closings { get; } =
        [(OnClose.Ask, "Ask &me"), (OnClose.Quit, "&Close the app fully"), (OnClose.KeepRunning, "Keep it &running, so the notification can come")];
    public static string Era(int era) => era == 0 ? "Before 1950" : $"{era}s";
}
