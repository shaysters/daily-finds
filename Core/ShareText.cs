namespace DailyFinds;

public static partial class ShareText
{
    public static string For(Pick pick, PlatformLink link) => $"{Line(pick)}\r\n{link.Address.AbsoluteUri}{(Free(pick) is { } free ? "\r\n" + free : "")}";

    /// <summary>What someone else may do with free music.</summary>
    internal static string? Free(Pick pick) => pick.Free is { } free ? "Free music. " + FreeMusic.Words(free.Licence) : null;

    /// <summary>Said while the sound is on its way. A whole song is already known, and only has to load.</summary>
    public static string Looking(Pick pick) => pick.Free == null ? "Finding a preview..." : "Loading the song...";
    public static string StillLooking(Pick pick) => pick.Free == null ? "Still looking for a preview." : "Still loading the song.";
    public static bool IsLooking(string line) => new[] { "Finding a preview...", "Loading the song...", "Still l" }.Any(start => line.StartsWith(start, StringComparison.Ordinal));

    /// <summary>A pick as one line of a list.</summary>
    public static string Row(Pick pick, string? label = null, AiLevel ai = AiLevel.None)
    {
        string year = pick.Year?.ToString() ?? "";
        string country = pick.CountryName ?? "";
        string[] parts = pick.Kind == PickKind.Artist ? [pick.GenreName, country, year == "" ? "" : "active since " + year] : [year, pick.GenreName, country];
        return string.Join(", ", parts.Where(part => part != "").Prepend($"{Heading(pick, label, ai)}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}"));
    }

    /// <summary>A warning comes before the name, so it is heard first.</summary>
    private static string Heading(Pick pick, string? label, AiLevel ai) => AiMusic.Label(ai) is not { } warning ? label ?? pick.Kind.ToString()
        : ai == AiLevel.Artist && pick.Kind == PickKind.Artist && label == null ? warning : $"{label ?? pick.Kind.ToString()}, {warning}";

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
        if (New(pick) is { Length: > 0 } reason) lines.Add(reason);
        if (pick.StartWith != null) lines.Add($"A song to start with: {pick.StartWith}.");
        if (pick.Free is { } free) lines.Add($"Free music from the {FreeMusic.Site}. Play preview plays {(pick.Kind == PickKind.Song ? "the whole song" : $"a whole song, {free.Song}")}. {FreeMusic.Words(free.Licence)}");
        if (pick.Explicitness == Explicitness.Yes && pick.Kind != PickKind.Artist) lines.Add("Labelled explicit.");
        if (pick.GenreText != null) lines.Add($"About {pick.GenreName}: {pick.GenreText}");
        return string.Join("\r\n", lines);
    }

    /// <summary>For example: Song: Title by Artist (1991, dream pop)</summary>
    public static string Line(Pick pick)
    {
        string details = string.Join(", ", new[] { pick.Year?.ToString(), pick.GenreName, pick.CountryName }.Where(part => !string.IsNullOrEmpty(part)));
        return $"{pick.Kind}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}{(details == "" ? "" : $" ({details})")}";
    }
}
