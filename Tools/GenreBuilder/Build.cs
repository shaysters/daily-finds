using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>Puts every genre in one family: overrides first, then the nearest known ancestor, then a word in its name.</summary>
internal static class Build
{
    internal const string Other = "Other genres";

    // Order settles ties, so the more specific family comes first.
    private static readonly (string Family, string[] Anchors)[] Families =
    [
        ("Metal", ["heavy metal", "metal"]),
        ("Punk and hardcore", ["punk rock", "punk", "hardcore punk"]),
        ("House and techno", ["house", "techno", "trance"]),
        ("Hip hop", ["hip-hop", "hip hop"]),
        ("Ambient and new age", ["ambient", "new age", "new-age", "drone"]),
        ("Experimental", ["experimental", "avant-garde", "noise", "industrial"]),
        ("Reggae and ska", ["reggae", "ska", "dub", "dancehall"]),
        ("R&B, soul and funk", ["rhythm and blues", "contemporary r&b", "soul", "funk", "disco"]),
        ("Gospel and religious", ["gospel", "christian", "religious", "church"]),
        ("Jazz", ["jazz"]),
        ("Blues", ["blues"]),
        ("Country and bluegrass", ["country", "bluegrass"]),
        ("Brazilian", ["samba", "sertanejo", "brega", "forró", "música popular brasileira", "music of brazil"]),
        ("Caribbean", ["calypso", "soca", "zouk", "music of the caribbean"]),
        ("Latin", ["latin", "cumbia", "salsa", "regional mexican", "reggaeton", "latin american", "tango", "son cubano", "música criolla"]),
        ("African", ["african", "afrobeat", "afrobeats", "music of africa", "african popular", "highlife"]),
        ("Middle Eastern", ["arabic", "middle eastern", "music of turkey", "persian traditional", "maqam"]),
        ("South Asian", ["indian classical", "music of india", "hindustani classical", "carnatic", "filmi"]),
        ("Southeast Asian", ["gamelan", "music of indonesia", "music of thailand", "music of vietnam", "music of the philippines"]),
        ("East Asian", ["chinese classical", "japanese classical", "music of japan", "music of korea", "music of china", "gagaku"]),
        ("Indigenous and Pacific", ["indigenous", "music of hawaii", "music of polynesia"]),
        ("Rock", ["rock"]),
        ("Electronic", ["electronic", "electronic dance", "dubstep", "club/dance"]),
        ("Pop", ["pop"]),
        ("Stage, screen and spoken", ["soundtrack", "musical theatre", "non-music", "spoken word", "film score", "comedy"]),
        ("Classical", ["classical", "western classical", "opera", "art"]),
        ("European folk", ["european folk", "celtic", "polka", "fado", "flamenco", "music of ireland", "schlager"]),
        ("Folk and singer-songwriter", ["folk", "traditional folk", "singer-songwriter"]),
    ];

    internal static void Run(string cache, string folder, string output)
    {
        var genres = JsonNode.Parse(File.ReadAllText(Path.Combine(cache, "genres.json")))!.AsArray()
            .ToDictionary(genre => (string)genre!["id"]!, genre => (string)genre!["name"]!);
        var sizes = Path.Combine(cache, "sizes.json") is var sizePath && File.Exists(sizePath)
            ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(sizePath))! : [];
        var overrides = Path.Combine(folder, "FamilyOverrides.json") is var overridePath && File.Exists(overridePath)
            ? JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(overridePath))! : [];
        var assigned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (family, names) in overrides)
            foreach (string name in names)
                if (!assigned.TryAdd(name, family)) Console.WriteLine($"listed twice: {name}");
        foreach (string name in assigned.Keys.Except(genres.Values, StringComparer.OrdinalIgnoreCase)) Console.WriteLine($"unknown override: {name}");

        var parents = new Dictionary<string, HashSet<string>>();
        var labels = new Dictionary<string, string>();
        var titles = new Dictionary<string, string>();
        foreach (var row in JsonNode.Parse(File.ReadAllText(Path.Combine(cache, "links.json")))!["results"]!["bindings"]!.AsArray())
        {
            string id = Value(row!, "mb")!;
            labels[id] = Value(row!, "label") ?? id;
            if (Value(row!, "title") is { } title) titles.TryAdd(id, title);
            string? parent = Value(row!, "parentMb") ?? (Value(row!, "parentLabel") is { } text ? "label:" + text : null);
            if (parent == null || parent == id) continue;
            if (!parents.TryGetValue(id, out var set)) parents[id] = set = [];
            set.Add(parent);
            labels.TryAdd(parent, Value(row!, "parentLabel") ?? parent);
        }

        var anchors = Families.SelectMany((family, order) => family.Anchors.Select(anchor => (anchor, order)))
            .GroupBy(pair => pair.anchor).ToDictionary(group => group.Key, group => group.Min(pair => pair.order));
        var result = new JsonArray();
        var byFamily = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (id, name) in genres.OrderBy(genre => genre.Value, StringComparer.OrdinalIgnoreCase))
        {
            string family = assigned.GetValueOrDefault(name) ?? Ancestor(id, name) ?? Word(name) ?? Other;
            if (!byFamily.TryGetValue(family, out var list)) byFamily[family] = list = [];
            list.Add(name);
            result.Add(new JsonObject
            {
                ["Id"] = id, ["Name"] = name, ["Family"] = family,
                ["ParentIds"] = new JsonArray([.. (parents.GetValueOrDefault(id) ?? []).Where(genres.ContainsKey).Order().Select(parent => (JsonNode)parent)]),
                ["Size"] = sizes.GetValueOrDefault(name),
                ["WikiTitle"] = titles.GetValueOrDefault(id)
            });
        }
        var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(output, "[\n" + string.Join(",\n", result.Select(row => row!.ToJsonString(options))) + "\n]\n");
        File.WriteAllLines(Path.Combine(cache, "families.txt"), byFamily.SelectMany(pair => new[] { $"## {pair.Key} ({pair.Value.Count})", string.Join("; ", pair.Value) }));
        foreach (var (family, names) in byFamily) Console.WriteLine($"{names.Count,5} {family}");

        string? Ancestor(string id, string name)
        {
            var seen = new HashSet<string> { id };
            var level = new List<string> { id };
            while (level.Count > 0)
            {
                var hits = level.SelectMany(node => new[] { labels.GetValueOrDefault(node), node == id ? name : null })
                    .Where(label => label != null && anchors.ContainsKey(Key(label))).Select(label => anchors[Key(label!)]).ToArray();
                if (hits.Length > 0) return Families[hits.Min()].Family;
                level = [.. level.SelectMany(node => parents.GetValueOrDefault(node) ?? []).Where(seen.Add)];
            }
            return null;
        }

        string? Word(string name)
        {
            string text = " " + Plain(name) + " ";
            return anchors.Where(pair => pair.Key != "art" && text.Contains(" " + Plain(pair.Key) + " "))
                .OrderByDescending(pair => pair.Key.Length).ThenBy(pair => pair.Value).Select(pair => Families[pair.Value].Family).FirstOrDefault();
        }
    }

    private static string? Value(JsonNode row, string name) => (string?)row[name]?["value"];

    private static string Key(string label)
    {
        string key = label.ToLowerInvariant();
        foreach (string ending in new[] { " music", " genre" }) if (key.EndsWith(ending)) key = key[..^ending.Length];
        return key;
    }

    private static string Plain(string text) => string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
        .Select(letter => char.IsLetterOrDigit(letter) ? letter : ' '));
}
