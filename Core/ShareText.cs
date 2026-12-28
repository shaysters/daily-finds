namespace DailyFinds;

public static class ShareText
{
    public static string For(Pick pick, PlatformLink link) => $"{Line(pick)}\r\n{link.Address.AbsoluteUri}";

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

    /// <summary>Why it was picked and what it is, for the details area.</summary>
    public static string Details(Pick pick, AiLevel ai = AiLevel.None)
    {
        var lines = new List<string>();
        if (AiMusic.Sentence(ai) is { } warning) lines.Add(warning);
        lines.Add(pick.Reason);
        if (pick.StartWith != null) lines.Add($"A song to start with: {pick.StartWith}.");
        if (pick.Explicitness != Explicitness.Unknown && pick.Kind != PickKind.Artist) lines.Add(pick.Explicitness == Explicitness.Yes ? "Labelled explicit." : "Labelled not explicit.");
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
