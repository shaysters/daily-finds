using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DailyFinds;

public sealed record ReceivedFind(Pick Pick, string Note, string From);

/// <summary>A find as one text message, for a friend on any device. docs/find-message.md describes the code at its end.</summary>
public static partial class FindMessage
{
    public const int MaxNote = 300, MaxName = 40;
    private const int MaxText = 300, MaxLinks = 3;

    public static string Write(Pick pick, string note, string from, PlatformLink link)
    {
        (note, from) = (Clean(note, MaxNote), Clean(from, MaxName));
        var data = new JsonObject
        {
            ["kind"] = pick.Kind.ToString().ToLowerInvariant(), ["id"] = pick.Id, ["title"] = pick.Title, ["artist"] = pick.ArtistName,
            ["artistIds"] = new JsonArray([.. pick.ArtistIds.Take(10).Select(id => (JsonNode)id)]), ["mainArtist"] = pick.MainArtist, ["startWith"] = pick.StartWith,
            ["year"] = pick.Year, ["genre"] = pick.GenreId, ["country"] = pick.CountryCode, ["isrc"] = pick.Isrc,
            ["explicit"] = pick.Explicitness switch { Explicitness.Yes => true, Explicitness.No => false, _ => (bool?)null },
            ["links"] = new JsonObject(pick.Links.Take(MaxLinks).Select(row => KeyValuePair.Create(row.Key, (JsonNode?)row.Value))), ["note"] = note, ["from"] = from,
            ["free"] = pick.Free is { } free ? new JsonObject { ["item"] = free.Item, ["file"] = free.File, ["song"] = free.Song, ["licence"] = free.Licence } : null
        };
        foreach (string name in data.Where(row => row.Value is null or JsonArray { Count: 0 } or JsonObject { Count: 0 } || row.Value.ToString() == "").Select(row => row.Key).ToArray()) data.Remove(name);
        string code = Convert.ToBase64String(Encoding.UTF8.GetBytes(data.ToJsonString(Short))).TrimEnd('=');
        string[] lines = [from == "" ? Words.Of("A music find for you, from Daily Finds.") : Words.Of("{name} found this for you with Daily Finds.", from), ShareText.Line(pick),
            note == "" ? "" : from == "" ? note : Words.Of("{name} says: {note}", from, note), link.Address.AbsoluteUri, ShareText.Free(pick) ?? "",
            Words.Of("If you have Daily Finds, copy this whole message and choose Add a find from a friend."), $"MusicFind1:{code};"];
        return string.Join("\r\n", lines.Where(line => line != ""));
    }

    /// <returns>Null when the text holds no whole find.</returns>
    public static ReceivedFind? Read(string text, GenreCatalogue genres, CountryCatalogue countries)
    {
        if (text.Length > 100_000) return null;
        foreach (Match match in Code().Matches(text))
            if (Parse(match.Groups[1].Value) is JsonObject data && Make(data, genres, countries) is { } find) return find;
        return null;
    }

    private static JsonNode? Parse(string code)
    {
        // Mail programs break long lines and put a sign before each one.
        code = Breaks().Replace(code, "");
        try { return JsonNode.Parse(Convert.FromBase64String(code + new string('=', (4 - code.Length % 4) % 4))); }
        catch (Exception error) when (error is FormatException or JsonException) { return null; }
    }

    // Everything here was written by someone else, so nothing is taken on trust.
    private static ReceivedFind? Make(JsonObject data, GenreCatalogue genres, CountryCatalogue countries)
    {
        try
        {
            string Field(string name, int most = MaxText) => Clean(data.Str(name), most);
            string id = Field("id", 100), title = Field("title"), artist = Field("artist"), from = Field("from", MaxName);
            PickKind? kind = Field("kind") switch { "song" => PickKind.Song, "artist" => PickKind.Artist, "album" => PickKind.Album, _ => null };
            if (kind == null || id == "" || title == "" || artist == "") return null;
            var genre = genres.Find(Field("genre"));
            var country = countries.Find(Field("country"));
            string? Optional(string name) => Field(name) is { Length: > 0 } value ? value : null;
            var links = data.At("links") is JsonObject given ? Platforms.Links(given.Select(row => row.Value.Str()).Where(address => address?.Length <= 500).Take(MaxLinks)) : [];
            return new(new(kind.Value, id, title, artist, [.. data.Rows("artistIds").Select(row => Clean(row.Str(), 100)).Where(row => row != "").Take(10)],
                data.Int("year") is { } year and >= 1000 and <= 2100 ? year : null, genre?.Id ?? "", genre?.Name ?? "", null, from == "" ? "From a friend." : $"From {from}.",
                Optional("isrc"), data.At("explicit")?.ToString() switch { "true" => Explicitness.Yes, "false" => Explicitness.No, _ => Explicitness.Unknown },
                links, genre == null ? [] : [genre.Id], Optional("startWith"), Optional("mainArtist"), country?.Code, country?.Name,
                Free: new FreeMusic(data.Str("free", "item") ?? "", data.Str("free", "file") ?? "", Clean(data.Str("free", "song"), MaxText), data.Str("free", "licence") ?? "").Checked()), Field("note", MaxNote), from);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or FormatException or JsonException) { return null; }
    }

    /// <summary>One line without hidden signs, such as those that turn text around.</summary>
    private static string Clean(string? text, int most)
    {
        text = Hidden().Replace(Gaps().Replace(text ?? "", " "), "").Trim();
        if (text.Length <= most) return text;
        return text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)].TrimEnd();
    }

    private static readonly JsonSerializerOptions Short = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex(@"MusicFind1:([A-Za-z0-9+/\s>]+);", RegexOptions.IgnoreCase)]
    private static partial Regex Code();
    [GeneratedRegex(@"[\s>]+")]
    private static partial Regex Breaks();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Gaps();
    [GeneratedRegex(@"[\p{Cc}\u200E\u200F\u202A-\u202E\u2066-\u2069\uFDD0-\uFDEF\uFFFE\uFFFF]")]
    private static partial Regex Hidden();
}
