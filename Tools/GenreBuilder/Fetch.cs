using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>Downloads the raw genre data. Everything is cached, so a stopped run carries on where it left off.</summary>
internal static class Fetch
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    static Fetch() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("DailyFinds/0.1");

    internal static async Task Genres(string cache)
    {
        string path = Path.Combine(cache, "genres.json");
        if (File.Exists(path)) return;
        var all = new JsonArray();
        int total = int.MaxValue;
        while (all.Count < total)
        {
            var page = await Retry($"https://musicbrainz.org/ws/2/genre/all?limit=100&offset={all.Count}&fmt=json");
            total = (int)page["genre-count"]!;
            foreach (var genre in page["genres"]!.AsArray()) all.Add(genre!.DeepClone());
            await Task.Delay(1100);
        }
        File.WriteAllText(path, all.ToJsonString());
        Console.WriteLine($"genres {all.Count}");
    }

    internal static async Task Links(string cache)
    {
        string path = Path.Combine(cache, "links.json");
        if (File.Exists(path)) return;
        const string query = """
            SELECT ?mb ?label ?parent ?parentMb ?parentLabel ?title WHERE {
              ?g wdt:P8052 ?mb .
              OPTIONAL { ?g rdfs:label ?label . FILTER(LANG(?label) = "en") }
              OPTIONAL { ?g wdt:P279 ?parent . OPTIONAL { ?parent wdt:P8052 ?parentMb } OPTIONAL { ?parent rdfs:label ?parentLabel . FILTER(LANG(?parentLabel) = "en") } }
              OPTIONAL { ?article schema:about ?g ; schema:isPartOf <https://en.wikipedia.org/> ; schema:name ?title }
            }
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://query.wikidata.org/sparql")
        {
            Content = new FormUrlEncodedContent([new("query", query)])
        };
        request.Headers.Accept.ParseAdd("application/sparql-results+json");
        using var response = await Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        File.WriteAllText(path, await response.Content.ReadAsStringAsync());
        Console.WriteLine("links saved");
    }

    internal static async Task Sizes(string cache)
    {
        string path = Path.Combine(cache, "sizes.json");
        var sizes = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path))! : [];
        var names = JsonNode.Parse(File.ReadAllText(Path.Combine(cache, "genres.json")))!.AsArray().Select(genre => (string)genre!["name"]!);
        foreach (string name in names.Where(name => !sizes.ContainsKey(name)).ToArray())
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var response = await Client.GetAsync("https://api.listenbrainz.org/1/lb-radio/tags?pop_begin=0&pop_end=100&count=1000&tag=" + Uri.EscapeDataString(name));
                    if (response.IsSuccessStatusCode)
                    {
                        sizes[name] = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray().Count;
                        if (Header(response, "X-RateLimit-Remaining") is <= 1)
                            await Task.Delay(TimeSpan.FromSeconds(1 + (Header(response, "X-RateLimit-Reset-In") ?? 10)));
                        break;
                    }
                }
                catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or IOException) { }
                if (attempt == 6) throw new IOException("ListenBrainz stopped answering at " + name);
                await Task.Delay(TimeSpan.FromSeconds(5 * (attempt + 1)));
            }
            if (sizes.Count % 50 == 0) Save();
        }
        Save();
        Console.WriteLine($"sizes {sizes.Count}, empty {sizes.Values.Count(size => size == 0)}");
        void Save() => File.WriteAllText(path, JsonSerializer.Serialize(sizes));
    }

    private static int? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) && int.TryParse(values.First(), out int value) ? value : null;

    private static async Task<JsonNode> Retry(string address)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            using var response = await Client.GetAsync(address);
            if (response.IsSuccessStatusCode && JsonNode.Parse(await response.Content.ReadAsStringAsync()) is { } node && node["error"] == null) return node;
            await Task.Delay(1500);
        }
        throw new IOException("Too busy: " + address);
    }
}
