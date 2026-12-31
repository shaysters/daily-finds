namespace DailyFinds;

/// <summary>The words of the settings, the same in every version. An &amp; marks the key on Windows.</summary>
public static class SettingsText
{
    public static string StartsNext => Words.Of("Changes start with your next new picks. Today's picks stay as they are.");
    public static string OnThisDay => Words.Of("On this day: an old album that came out on the same &date");
    public static string AiNote => Words.Of("Warnings come from community lists, MusicBrainz and Soul Over AI. They can be wrong, and some AI music has no warning.");
    public static string LyricsNote => Words.Of("With an \"only\" choice, music with no label is left out. Labels come from Deezer and Apple and can be wrong.");
    public static string SurpriseNote => Words.Of("On a surprise day, every pick comes from genres you did not choose. If every genre is ticked, there is nothing left to surprise you with.");
    public static string CountryNote => Words.Of("Some countries have regions under them. A country covers the music of all its regions, so to hear only a region, tick it without its country. Local artists often have no genre listed, so they mostly come up when every genre is ticked. The language is the one the song or album is titled in. Well known leaves local artists out. Radio hits only come from US charts, so these choices do not apply to them.") + " " + Words.Of("Under Languages are some that belong to no one country, such as Latin, or that are rarely heard, such as Innu. Their music can come from anywhere, and together they share one turn.");
    public static string Local => Words.Of("Include &local artists, little known outside their area");
    public static string Native => Words.Of("Only music in the country's own lan&guages");
    public static string Collaborations => Words.Of("Also when they are a &guest or collaborator");
    public static string Subgenres => Words.Of("Also its s&ubgenres");
    public static string ListedUnder => Words.Of("Also music found through &other genres that is listed under it");

    public static IReadOnlyList<(Popularity Value, string Text)> Popularities =>
    [
        (Popularity.Balanced, Words.Of("&Balanced: anything at all")), (Popularity.HiddenGems, Words.Of("&Hidden gems: music few people play")),
        (Popularity.WellKnown, Words.Of("&Well known: music many people play")), (Popularity.RadioHits, Words.Of("&Radio hits: songs from the yearly US charts"))
    ];
    public static IReadOnlyList<(LyricsChoice Value, string Text)> Lyrics =>
        [(LyricsChoice.Any, Words.Of("&Any songs")), (LyricsChoice.NonExplicitOnly, Words.Of("&Non-explicit songs only")), (LyricsChoice.ExplicitOnly, Words.Of("&Explicit songs only"))];
    public static IReadOnlyList<(AiChoice Value, string Text)> Ai =>
        [(AiChoice.Warn, Words.Of("&Include them, with a warning before the name")), (AiChoice.LeaveOut, Words.Of("&Leave them out, also when it is not certain"))];
    public static string FreeTitle => Words.Of("Free-to-use music");
    public static string FreeNote => Words.Of("Free music comes from the Internet Archive, and you can play whole songs in the app. Its country, popularity and lyrics are not known. So mixed in, it only comes with every country, any language, any songs, and balanced or hidden gems. Only free music needs any songs under Lyrics, and does not follow your country and popularity choices. Its AI warnings come only from what the uploader wrote. \"On this day\" stays as it is.");
    public static IReadOnlyList<(FreeChoice Value, string Text)> Free =>
        [(FreeChoice.LeaveOut, Words.Of("Leave it ou&t")), (FreeChoice.MixIn, Words.Of("Mi&x it in now and then")), (FreeChoice.Only, Words.Of("Only &free music"))];
    public static string ClosingTitle => Words.Of("When I close the window, with the notification on");
    public static IReadOnlyList<(OnClose Value, string Text)> Closings =>
        [(OnClose.Ask, Words.Of("Ask &me")), (OnClose.Quit, Words.Of("&Close the app fully")), (OnClose.KeepRunning, Words.Of("Keep it &running, so the notification can come"))];
    public static string Era(int era) => era == 0 ? Words.Of("Before 1950") : Words.Of("{year}s", era);
}
