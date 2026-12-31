namespace DailyFinds;

public static partial class ShareText
{
    public static string For(Pick pick, PlatformLink link) => $"{Line(pick)}\r\n{link.Address.AbsoluteUri}{(Free(pick) is { } free ? "\r\n" + free : "")}";

    /// <summary>What someone else may do with free music.</summary>
    internal static string? Free(Pick pick) => pick.Free is { } free ? Words.Of("Free music.") + " " + FreeMusic.Allows(free.Licence) : null;

    /// <summary>Said while the sound is on its way. A whole song is already known, and only has to load.</summary>
    public static string Looking(Pick pick) => pick.Free == null ? Words.Of("Finding a preview...") : Words.Of("Loading the song...");
    public static string StillLooking(Pick pick) => pick.Free == null ? Words.Of("Still looking for a preview.") : Words.Of("Still loading the song.");
    public static bool IsLooking(string line) => new[] { Words.Of("Finding a preview..."), Words.Of("Loading the song..."), Words.Of("Still looking for a preview."), Words.Of("Still loading the song.") }.Contains(line);

    /// <summary>Song, Artist or Album, on its own before a colon.</summary>
    public static string KindName(PickKind kind) => kind switch { PickKind.Song => Words.Of("Song"), PickKind.Artist => Words.Of("Artist"), _ => Words.Of("Album") };

    /// <summary>The country or region, or the language when it was found by that.</summary>
    private static string Place(Pick pick) => Country.Language(pick.CountryCode) ? Words.Of("in {language}", Words.Place(pick.CountryName)) : Words.Place(pick.CountryName);

    /// <summary>A pick as one line of a list.</summary>
    public static string Row(Pick pick, string? label = null, AiLevel ai = AiLevel.None)
    {
        string year = pick.Year?.ToString() ?? "";
        string country = Place(pick);
        string[] parts = pick.Kind == PickKind.Artist ? [pick.GenreName, country, year == "" ? "" : Words.Of("active since {year}", year)] : [year, pick.GenreName, country];
        return string.Join(", ", parts.Where(part => part != "").Prepend($"{Heading(pick, label, ai)}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}"));
    }

    /// <summary>A warning comes before the name, so it is heard first.</summary>
    private static string Heading(Pick pick, string? label, AiLevel ai) => AiMusic.Label(ai) is not { } warning ? label ?? KindName(pick.Kind)
        : ai == AiLevel.Artist && pick.Kind == PickKind.Artist && label == null ? warning : $"{label ?? KindName(pick.Kind)}, {warning}";

    /// <summary>The part of the reason that the row, which has the genre and country, does not say already.</summary>
    private static string New(Pick pick)
    {
        string text = pick.Reason.Replace($"Local music from {pick.CountryName}, with", "A local artist with").Replace($", in {pick.GenreName}.", ".");
        foreach (string known in new[] { $"From {pick.CountryName}.", "No genre is listed.", "Titled in one of the country's own languages.", "Found through a song titled in one of the country's own languages." }) text = text.Replace(known, "");
        if (text.StartsWith($"From {pick.GenreName}, ", StringComparison.Ordinal)) text = Chosen().Replace(text[$"From {pick.GenreName}, ".Length..], "");
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(drawn from every genre|one of your genres)(, in your [a-z ]+ range)?\.")]
    private static partial System.Text.RegularExpressions.Regex Chosen();

    /// <summary>What there is to know beyond the row, for the details area. Can be empty.</summary>
    public static string Details(Pick pick, AiLevel ai = AiLevel.None)
    {
        var lines = new List<string>();
        if (AiMusic.Sentence(ai) is { } warning) lines.Add(warning);
        if (New(pick) is { Length: > 0 } reason) lines.Add(Reasons.Show(reason));
        if (pick.StartWith != null) lines.Add(Words.Of("A song to start with: {title}.", pick.StartWith));
        if (pick.Free is { } free) lines.Add((pick.Kind == PickKind.Song ? Words.Of("Free music from the Internet Archive. Play preview plays the whole song.") : Words.Of("Free music from the Internet Archive. Play preview plays a whole song, {title}.", free.Song)) + " " + FreeMusic.Allows(free.Licence));
        if (pick.Explicitness == Explicitness.Yes && pick.Kind != PickKind.Artist) lines.Add(Words.Of("Labelled explicit."));
        if (pick.GenreText != null) lines.Add(Words.Of("About {name}: {text}", pick.GenreName, pick.GenreText));
        return string.Join("\r\n", lines);
    }

    /// <summary>For example: Song: Title by Artist (1991, dream pop)</summary>
    public static string Line(Pick pick)
    {
        string details = string.Join(", ", new[] { pick.Year?.ToString(), pick.GenreName, Place(pick) }.Where(part => !string.IsNullOrEmpty(part)));
        return $"{KindName(pick.Kind)}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}{(details == "" ? "" : $" ({details})")}";
    }
}
