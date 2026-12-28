using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DailyFinds;

internal sealed partial class Wiki(Http http, TimeProvider time)
{
    private readonly ConcurrentDictionary<int, IReadOnlyList<Hit>> years = new();

    internal async Task<string?> GenreText(string title, CancellationToken c)
    {
        var page = await http.Json("https://en.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(title.Replace(' ', '_')), c).ConfigureAwait(false);
        if (page.Str("type") == "disambiguation" || page.Str("extract") is not { } text) return null;
        text = Spaces().Replace(text, " ").Trim();
        if (text.Length <= 400) return text;
        int end = text.LastIndexOf(". ", 400, StringComparison.Ordinal);
        return end > 40 ? text[..(end + 1)] : text[..text.LastIndexOf(' ', 400)] + "...";
    }

    /// <summary>The start of the English article about an artist, or else a few words on who they are.</summary>
    internal async Task<string?> ArtistText(string item, CancellationToken c)
    {
        var answer = await http.Json($"https://www.wikidata.org/w/api.php?action=wbgetentities&redirects=yes&ids={Uri.EscapeDataString(item)}&props=sitelinks%7Cdescriptions&sitefilter=enwiki&languages=en&format=json", c).ConfigureAwait(false);
        // The item may have moved, and then it comes under its new name.
        var entity = (answer.At("entities") as System.Text.Json.Nodes.JsonObject)?.Select(row => row.Value).FirstOrDefault();
        if (entity.Str("sitelinks", "enwiki", "title") is { } title && await GenreText(title, c).ConfigureAwait(false) is { } text) return text;
        return entity.Str("descriptions", "en", "value") is { Length: > 0 } few ? char.ToUpperInvariant(few[0]) + few[1..].TrimEnd('.') + "." : null;
    }

    internal async Task<IReadOnlyList<Hit>> HitsOf(int year, CancellationToken c)
    {
        if (years.TryGetValue(year, out var known)) return known;
        var page = await http.Json($"https://en.wikipedia.org/w/api.php?action=parse&page=Billboard_Year-End_Hot_100_singles_of_{year}&prop=wikitext&format=json&redirects=1", c).ConfigureAwait(false);
        Hit[] hits = page.Str("parse", "wikitext", "*") is { } text ? [.. Rows(text, year)] : [];
        // Only remembered when it was really read, or there is no such page.
        if (page?["parse"] != null || page.Str("error", "code") == "missingtitle") years[year] = hits;
        return hits;
    }

    private static IEnumerable<Hit> Rows(string text, int year)
    {
        text = Attribute().Replace(Notes().Replace(text, ""), "");
        foreach (string row in text.Split("\n|-").Skip(1))
        {
            var cells = CellBreak().Split("\n" + row[Math.Max(0, row.IndexOf('\n'))..].TrimStart('\n')).Select(cell => cell.Trim()).ToArray();
            int title = Array.FindIndex(cells, cell => Quoted().IsMatch(cell));
            if (title < 0 || title + 1 >= cells.Length) continue;
            string song = Clean(Quoted().Match(cells[title]).Groups[1].Value), artist = Guest().Split(Clean(cells[title + 1]))[0].Trim();
            if (song.Length > 0 && artist.Length > 0) yield return new(year, song, artist);
        }
    }

    private static string Clean(string cell)
    {
        cell = Template().Replace(cell, "");
        cell = Link().Replace(cell, "$1").Replace("''", "").Replace("[", "").Replace("]", "").Replace("{", "").Replace("}", "");
        int style = cell.LastIndexOf('|');
        return Spaces().Replace(WebUtility.HtmlDecode(cell[(style + 1)..]), " ").Trim().Trim('"').Trim();
    }

    internal async Task<IReadOnlyList<AlbumOfDay>> OnThisDay(DateOnly date, CancellationToken c)
    {
        var dates = Enumerable.Range(1950, Math.Max(0, time.GetLocalNow().Year - 1950)).Where(year => date.Day <= DateTime.DaysInMonth(year, date.Month))
            .Select(year => $"\"{year}{date.ToString("-MM-dd", CultureInfo.InvariantCulture)}T00:00:00Z\"^^xsd:dateTime");
        string query = $$"""
            SELECT ?title ?artist ?d ?mb WHERE {
              VALUES ?d { {{string.Join(' ', dates)}} }
              ?a wdt:P577 ?d ; wdt:P436 ?mb ; wdt:P175 ?p .
              ?a rdfs:label ?title . FILTER(LANG(?title) = "en")
              ?p rdfs:label ?artist . FILTER(LANG(?artist) = "en")
            } LIMIT 500
            """;
        var answer = await http.Json("https://query.wikidata.org/sparql", c, query).ConfigureAwait(false);
        return [.. answer.Rows("results", "bindings").Select(row => (Id: row.Str("mb", "value"), Title: row.Str("title", "value"), Artist: row.Str("artist", "value"), Date: row.Str("d", "value")))
            .Where(row => row.Id != null && row.Title != null && row.Date?.Length >= 10 && row.Date.AsSpan(4, 6).SequenceEqual(date.ToString("-MM-dd", CultureInfo.InvariantCulture)))
            .DistinctBy(row => row.Id).Select(row => new AlbumOfDay(row.Id!, row.Title!, row.Artist ?? "", int.Parse(row.Date!.AsSpan(0, 4), CultureInfo.InvariantCulture)))];
    }

    [GeneratedRegex(@"<ref[^>]*/>|<ref.*?</ref>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Notes();
    [GeneratedRegex("\\b(?:scope|style|class|rowspan|colspan|width|align|valign|id|data-sort-\\w+)\\s*=\\s*(?:\"[^\"]*\"|[^\\s|]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();
    [GeneratedRegex(@"\|\||\n[|!]")]
    private static partial Regex CellBreak();
    [GeneratedRegex("\"(.+?)\"(?!\\w)")]
    private static partial Regex Quoted();
    [GeneratedRegex(@"\s+(?:featuring|feat\.?|ft\.?)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Guest();
    [GeneratedRegex(@"\{\{[^{}]*\}\}")]
    private static partial Regex Template();
    [GeneratedRegex(@"\[\[(?:[^\[\]|]*\|)?([^\[\]|]*)\]\]")]
    private static partial Regex Link();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
