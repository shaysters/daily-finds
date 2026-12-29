using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>Free-to-use music on the Internet Archive: small labels that share theirs under Creative Commons, and records from over 100 years ago.</summary>
internal sealed partial class Archive(Http http)
{
    // The apps load a whole song before it plays, up to 20 MB.
    private const int Rows = 50, MostPages = 100, MostBytes = 20 * 1024 * 1024, Shortest = 30, Longest = 20 * 60;

    /// <exception cref="SourceException">The Archive could not be reached.</exception>
    internal async Task<IReadOnlyList<FreeRelease>> Releases(FreeAsk ask, CancellationToken c)
    {
        // Copyright in US recordings ends after 100 years. One more, because the year on a page can be when it was recorded.
        int old = ask.Year - 102;
        string shared = "(collection:netlabels AND licenseurl:*creativecommons*)";
        // An old record holds one or two songs, so it is no album.
        string which = ask.Kind == PickKind.Album ? shared : $"({shared} OR (collection:georgeblood AND year:[1890 TO {old}]))";
        string query = $"{which} AND mediatype:audio AND creator:* AND subject:({string.Join(" OR ", ask.Genres.Select(genre => $"\"{genre.Replace("\"", "").Replace("\\", "")}\""))})";
        if (ask.Eras != null) query += $" AND ({string.Join(" OR ", ask.Eras.Select(era => era == 0 ? "year:[1000 TO 1949]" : $"year:[{era} TO {era + 9}]"))})";
        var answer = await Page(1).ConfigureAwait(false);
        int pages = (int)Math.Min(MostPages, ((answer.Long("response", "numFound") ?? 0) + Rows - 1) / Rows), page = 1 + (int)(ask.Start * pages);
        if (page > 1 && page <= pages) answer = await Page(page).ConfigureAwait(false);
        return [.. answer.Rows("response", "docs").Select(row => Read(row, old)).OfType<FreeRelease>()];

        Task<JsonNode?> Page(int number) => http.Json("https://archive.org/advancedsearch.php?output=json&fl[]=identifier&fl[]=title&fl[]=creator&fl[]=year&fl[]=subject&fl[]=licenseurl"
            + $"&rows={Rows}&page={number}&q={Uri.EscapeDataString(query)}", c);
    }

    private static FreeRelease? Read(JsonNode row, int old)
    {
        string? item = row.Str("identifier"), title = Texts(row, "title").FirstOrDefault(), artist = Texts(row, "creator").FirstOrDefault();
        if (!FreeMusic.IsItem(item) || title == null || artist == null || Many().IsMatch(artist) || Talk().IsMatch(title)) return null;
        int? year = row.Int("year") ?? (int.TryParse(row.Str("year"), CultureInfo.InvariantCulture, out int written) ? written : null);
        if (year is < 1800 or > 2200) year = null;
        // Without a licence, only its age makes it free.
        if ((FreeMusic.LicenceOf(row.Str("licenseurl")) ?? (item!.StartsWith("78_", StringComparison.Ordinal) && year >= 1890 && year <= old ? FreeMusic.Old : null)) is not { } licence) return null;
        string[] tags = [.. Texts(row, "subject").SelectMany(text => text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct().Take(60)];
        artist = Calm(artist);
        title = Calm(Clean(title, artist));
        return title == "" ? null : new(item!, title, artist, year, tags, licence);
    }

    /// <summary>Its songs, in order, each once.</summary>
    /// <exception cref="SourceException">The Archive could not be reached.</exception>
    internal async Task<IReadOnlyList<FreeTrack>> Tracks(FreeRelease release, CancellationToken c)
    {
        var answer = await http.Json("https://archive.org/metadata/" + Uri.EscapeDataString(release.Item), c).ConfigureAwait(false);
        if (answer.At("metadata", "access-restricted-item")?.ToString() == "true" || answer.At("is_dark")?.ToString() == "true") return [];
        return [.. answer.Rows("files")
            .Where(file => file.Str("name") is { } name && name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) && file.At("private")?.ToString() != "true"
                && Length(file.Str("length")) is >= Shortest and <= Longest && long.TryParse(file.At("size")?.ToString(), CultureInfo.InvariantCulture, out long size) && size <= MostBytes)
            // The better sounding file, when a song is there twice.
            .OrderByDescending(file => file.Str("format") == "VBR MP3")
            .Select(file => Make(file, file.Str("name")!)).OfType<FreeTrack>().DistinctBy(track => Names.Key(track.Title)).OrderBy(track => track.File, StringComparer.OrdinalIgnoreCase)];

        FreeTrack? Make(JsonNode file, string name)
        {
            string artist = Texts(file, "artist").Concat(Texts(file, "creator")).FirstOrDefault() ?? release.Artist;
            if (Many().IsMatch(artist)) artist = release.Artist;
            artist = Calm(artist);
            string title = Clean(file.Str("title") is { } given ? Listed().Replace(given, "") : Number().Replace(Path.GetFileNameWithoutExtension(name).Replace('_', ' '), ""), artist);
            // The record's own title is the better one, because the other side is often named there too.
            if (release.Licence == FreeMusic.Old) (title, artist) = (release.Title, release.Artist);
            return title == "" || new FreeMusic(release.Item, name, title, release.Licence).Checked() == null ? null : new(name, Calm(title), artist);
        }
    }

    private static IEnumerable<string> Texts(JsonNode row, string name) =>
        (row.At(name) is JsonArray several ? several.Select(one => one.Str()) : [row.At(name)?.ToString()]).OfType<string>().Select(text => Gaps().Replace(text, " ").Trim()).Where(text => text.Length is > 0 and <= 300);

    /// <summary>Seconds, from 250.38 or 04:10 or 1:02:03.</summary>
    private static double Length(string? text)
    {
        double all = 0;
        foreach (string part in (text ?? "").Split(':'))
            if (double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)) all = all * 60 + number; else return 0;
        return all;
    }

    /// <summary>Without the label's number, and the artist's name in front.</summary>
    private static string Clean(string title, string artist)
    {
        string plain = Code().Replace(title, "").Trim();
        foreach (string dash in new[] { " - ", " – ", " — ", ": " })
            if (plain.StartsWith(artist + dash, StringComparison.OrdinalIgnoreCase)) { plain = plain[(artist.Length + dash.Length)..].Trim(); break; }
        return plain == "" ? title.Trim() : plain;
    }

    /// <summary>Old records are often typed all in capitals, which a screen reader may spell out.</summary>
    private static string Calm(string text) => text.Any(char.IsLower) || text.Count(char.IsLetter) < 5 ? text : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant());

    // Several artists, or the label instead of the artist.
    [GeneratedRegex(@"^\s*(?:v\.?\s*/?\s*a\.?|various(?: artists?)?|varios(?: artistas)?|unknown(?: artist)?|n/?a|compilation)\s*$|\b(?:net ?labels?|records|recordings)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Many();
    [GeneratedRegex(@"\b(?:podcast|radio ?show|dj ?set|dj ?mix|mixtape|interview|audiobook)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Talk();
    [GeneratedRegex(@"^\s*\[[^\]]*\d[^\]]*\]\s*|\s*\[[^\]]*\d[^\]]*\]\s*$")]
    private static partial Regex Code();
    [GeneratedRegex(@"^\s*\d{1,3}\s*[-.)]*\s*(?=\D)")]
    private static partial Regex Number();
    [GeneratedRegex(@"^\s*0\d\s*[-.]\s+(?=\S)")]
    private static partial Regex Listed();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Gaps();
}
