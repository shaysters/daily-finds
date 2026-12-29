using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>Free-to-use music on the Internet Archive: from small labels that share theirs under Creative Commons. Its old records are left out, because the years given for them are often wrong, and only their age could make them free.</summary>
internal sealed partial class Archive(Http http)
{
    // Nothing on these labels is that old. An earlier year is a mistake, or part of a story.
    private const int FirstYear = 1950;
    // The apps load a whole song before it plays, up to 20 MB.
    private const int Rows = 50, MostPages = 100, MostBytes = 20 * 1024 * 1024, Shortest = 30, Longest = 20 * 60;

    /// <exception cref="SourceException">The Archive could not be reached.</exception>
    internal async Task<IReadOnlyList<FreeRelease>> Releases(FreeAsk ask, CancellationToken c)
    {
        int[]? eras = ask.Eras?.Where(era => era >= FirstYear).ToArray();
        if (eras is []) return [];
        string query = $"collection:netlabels AND licenseurl:*creativecommons* AND mediatype:audio AND creator:* AND subject:({string.Join(" OR ", ask.Genres.Select(genre => $"\"{genre.Replace("\"", "").Replace("\\", "")}\""))})";
        if (eras != null) query += $" AND ({string.Join(" OR ", eras.Select(era => $"year:[{era} TO {era + 9}]"))})";
        var answer = await Page(1).ConfigureAwait(false);
        int pages = (int)Math.Min(MostPages, ((answer.Long("response", "numFound") ?? 0) + Rows - 1) / Rows), page = 1 + (int)(ask.Start * pages);
        if (page > 1 && page <= pages) answer = await Page(page).ConfigureAwait(false);
        return [.. answer.Rows("response", "docs").Select(Read).OfType<FreeRelease>()];

        Task<JsonNode?> Page(int number) => http.Json("https://archive.org/advancedsearch.php?output=json&fl[]=identifier&fl[]=title&fl[]=creator&fl[]=year&fl[]=subject&fl[]=licenseurl"
            + $"&rows={Rows}&page={number}&q={Uri.EscapeDataString(query)}", c);
    }

    private static FreeRelease? Read(JsonNode row)
    {
        string? item = row.Str("identifier"), title = Texts(row, "title").FirstOrDefault(), artist = Texts(row, "creator").FirstOrDefault();
        if (!FreeMusic.IsItem(item) || title == null || artist == null || Many().IsMatch(artist) || Talk().IsMatch(title)) return null;
        int? year = row.Int("year") ?? (int.TryParse(row.Str("year"), CultureInfo.InvariantCulture, out int written) ? written : null);
        if (year is < FirstYear or > 2200) year = null;
        if (FreeMusic.LicenceOf(row.Str("licenseurl")) is not { } licence) return null;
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
        var songs = answer.Rows("files")
            .Where(file => file.Str("name") is { } name && name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) && file.At("private")?.ToString() != "true"
                && Length(file.Str("length")) is >= Shortest and <= Longest && long.TryParse(file.At("size")?.ToString(), CultureInfo.InvariantCulture, out long size) && size <= MostBytes)
            .ToArray();
        // Their own numbers give the order, unless they start again on a second disc or some have none.
        var places = songs.DistinctBy(file => file.Str("name")).ToDictionary(file => file.Str("name")!, Place);
        bool counted = places.Values.All(place => place > 0) && songs.GroupBy(Place).All(same => same.Select(file => Names.Key(Title(file))).Distinct().Count() == 1);
        return [.. songs
            // The better sounding file, when a song is there twice.
            .OrderByDescending(file => file.Str("format") == "VBR MP3")
            .Select(file => Make(file, file.Str("name")!)).OfType<FreeTrack>().DistinctBy(track => Names.Key(track.Title)).OrderBy(track => counted ? places[track.File] : 0).ThenBy(track => track.File, StringComparer.OrdinalIgnoreCase)];

        static string Title(JsonNode file) => file.Str("title") is { } given ? Unlisted(given, file) : Number().Replace(Path.GetFileNameWithoutExtension(file.Str("name")!).Replace('_', ' '), "");

        FreeTrack? Make(JsonNode file, string name)
        {
            string artist = Texts(file, "artist").Concat(Texts(file, "creator")).FirstOrDefault() ?? release.Artist;
            if (Many().IsMatch(artist)) artist = release.Artist;
            artist = Calm(artist);
            string title = file.Str("title") is { } given ? Unlisted(WithoutArtist(Unlisted(given, file), artist), file) : WithoutArtist(Title(file), artist);
            return title == "" || new FreeMusic(release.Item, name, title, release.Licence).Checked() == null ? null : new(name, Calm(title), artist);
        }
    }

    /// <summary>Its place on the release, or 0. Written as 3 or 3/12.</summary>
    private static int Place(JsonNode file) => int.TryParse((file.At("track")?.ToString() ?? "").Split('/')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int place) ? place : 0;

    /// <summary>A title without its place in front, but with any number that belongs to it.</summary>
    private static string Unlisted(string title, JsonNode file) => Listed().Match(title) is { Success: true } found
        && (found.Groups[1].Value[0] == '0' || found.Groups[2].Success && int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture) == Place(file)) ? title[found.Length..] : title;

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
        string plain = WithoutArtist(Code().Replace(title, ""), artist);
        return plain == "" ? title.Trim() : plain;
    }

    private static string WithoutArtist(string title, string artist)
    {
        string plain = title.Trim();
        foreach (string dash in new[] { " - ", " – ", " — ", ": " })
            if (plain.StartsWith(artist + dash, StringComparison.OrdinalIgnoreCase)) { plain = plain[(artist.Length + dash.Length)..].Trim(); break; }
        return plain == "" ? title.Trim() : plain;
    }

    /// <summary>Some names are typed all in capitals, which a screen reader may spell out.</summary>
    private static string Calm(string text) => text.Any(char.IsLower) || text.Count(char.IsLetter) < 5 ? text : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant());

    // Several artists, or the label instead of the artist.
    [GeneratedRegex(@"^\s*(?:v\.?\s*/?\s*a\.?|various(?: artists?)?|varios(?: artistas)?|unknown(?: artist)?|n/?a|compilation)\s*$|\b(?:net ?labels?|records|recordings)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Many();
    [GeneratedRegex(@"\b(?:podcast|radio ?show|dj ?set|dj ?mix|mixtape|various|compilation|interview|audiobook)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Talk();
    [GeneratedRegex(@"^\s*\[[^\]\s]*\d[^\]\s]*\]\s*|\s*\[[^\]\s]*\d[^\]\s]*\]\s*$")]
    private static partial Regex Code();
    [GeneratedRegex(@"^\s*\d{1,3}\s*[-.)]*\s*(?=\D)")]
    private static partial Regex Number();
    [GeneratedRegex(@"^\s*(\d{1,2})(?:\s*([-.)])\s+|\s+)(?=\S)")]
    private static partial Regex Listed();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Gaps();
}
