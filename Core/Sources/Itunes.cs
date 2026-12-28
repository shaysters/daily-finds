using System.Text.Json.Nodes;

namespace DailyFinds;

internal sealed class Itunes(Http http)
{
    internal async Task<JsonNode?> Find(PickKind kind, string title, string artist, CancellationToken c, string? country = null)
    {
        var names = new Spelling([title], [artist], []);
        return await In(null).ConfigureAwait(false) ?? ((Country.Shop(country) ?? (country == null ? Home(title + artist) : null)) is { } shop and not "US" ? await In(shop).ConfigureAwait(false) : null);

        Task<JsonNode?> In(string? shop) => Search(kind, title, artist, names, shop, c);
    }

    internal Task<JsonNode?> Spelled(PickKind kind, Spelling names, string? country, CancellationToken c) => First(names.Searches().Take(3), search => Search(kind, search.Title, search.Artist, names, country, c));

    private static async Task<JsonNode?> First<T>(IEnumerable<T> items, Func<T, Task<JsonNode?>> look)
    {
        foreach (var item in items) if (await look(item).ConfigureAwait(false) is { } found) return found;
        return null;
    }

    /// <summary>A country whose shop writes names in the alphabet of these. The shops elsewhere mostly use Latin letters.</summary>
    internal static string? Home(string words)
    {
        foreach (char letter in words)
            switch (letter)
            {
                case >= '\u3040' and <= '\u30FF': return "JP";
                case >= '\uAC00' and <= '\uD7A3': return "KR";
                case 'і' or 'ї' or 'є' or 'ґ' or 'І' or 'Ї' or 'Є' or 'Ґ': return "UA";
            }
        foreach (char letter in words)
            switch (letter)
            {
                case >= '\u0400' and <= '\u052F': return "RU";
                case >= '\u4E00' and <= '\u9FFF': return "TW";
                case >= '\u0370' and <= '\u03FF': return "GR";
                case >= '\u0590' and <= '\u05FF': return "IL";
                case >= '\u0600' and <= '\u06FF': return "EG";
                case >= '\u0900' and <= '\u0DFF': return "IN";
                case >= '\u0E00' and <= '\u0E7F': return "TH";
                case >= '\u10A0' and <= '\u10FF': return "GE";
                case >= '\u0530' and <= '\u058F': return "AM";
            }
        return null;
    }

    private async Task<JsonNode?> Search(PickKind kind, string title, string artist, Spelling names, string? country, CancellationToken c)
    {
        var answer = await http.Json($"https://itunes.apple.com/search?term={Uri.EscapeDataString(artist + " " + title)}&entity={(kind == PickKind.Album ? "album" : "song")}&limit=25{(country == null ? "" : "&country=" + Uri.EscapeDataString(country))}", c).ConfigureAwait(false);
        return answer.Rows("results").FirstOrDefault(row => names.Title(row.Str(kind == PickKind.Album ? "collectionName" : "trackName")) && names.Artist(row.Str("artistName")));
    }

    internal static Explicitness Label(PickKind kind, JsonNode? item) => item.Str(kind == PickKind.Album ? "collectionExplicitness" : "trackExplicitness") switch
    {
        "explicit" => Explicitness.Yes,
        "cleaned" or "notExplicit" => Explicitness.No,
        _ => Explicitness.Unknown
    };
}
