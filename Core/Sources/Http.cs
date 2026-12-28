using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>Asks the music services for data, one request at a time per service and within the limits each one sets.</summary>
public sealed class Http
{
    private sealed class Lane
    {
        internal readonly SemaphoreSlim Turn = new(1);
        // On the clock that only counts forward, so setting the time of day cannot make a wait longer.
        internal long Next;
    }

    private readonly ConcurrentDictionary<string, Lane> lanes = new();
    private readonly HttpClient client;
    private readonly TimeProvider time;

    public Http(HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        client = new(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"DailyFinds/{AppInfo.Version}");
        this.time = time ?? TimeProvider.System;
    }

    /// <returns>The answer, or null when the service says there is no such thing.</returns>
    /// <exception cref="SourceException">The service could not be reached, or stayed busy.</exception>
    public async Task<JsonNode?> Json(string address, CancellationToken c, string? form = null, string? json = null)
    {
        var uri = new Uri(address);
        bool musicBrainz = uri.Host == "musicbrainz.org";
        // It often refuses most requests, but quickly, and answers in the end.
        int tries = musicBrainz ? 20 : 3, lost = 0;
        var lane = lanes.GetOrAdd(uri.Host, _ => new());
        Exception? problem = null;
        for (int attempt = 1; attempt <= tries; attempt++)
        {
            await lane.Turn.WaitAsync(c).ConfigureAwait(false);
            try
            {
                var wait = lane.Next == 0 ? TimeSpan.Zero : time.GetElapsedTime(time.GetTimestamp(), lane.Next);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, time, c).ConfigureAwait(false);
                if (musicBrainz) lane.Next = In(1.1);
                using var request = new HttpRequestMessage(form == null && json == null ? HttpMethod.Get : HttpMethod.Post, uri);
                request.Headers.Accept.ParseAdd(uri.Host == "query.wikidata.org" ? "application/sparql-results+json" : "application/json");
                if (form != null) request.Content = new FormUrlEncodedContent([new("query", form)]);
                if (json != null) request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, c).ConfigureAwait(false);
                if (Header(response, "X-RateLimit-Remaining") == 0)
                    lane.Next = In(1 + Math.Clamp(Header(response, "X-RateLimit-Reset-In") ?? 10, 0, 120));
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    lane.Next = In(Math.Clamp(Header(response, "Retry-After") ?? 10, 5, 120));
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return null;
                if (response.IsSuccessStatusCode)
                {
                    var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(c).ConfigureAwait(false));
                    // Deezer says that it is too busy inside a normal answer.
                    if (uri.Host != "api.deezer.com" || answer.Int("error", "code") is not (4 or 700)) return answer;
                    lane.Next = In(5);
                    throw new HttpRequestException(answer.Str("error", "message") ?? "Busy");
                }
                problem = new HttpRequestException($"{(int)response.StatusCode}");
            }
            catch (Exception error) when (error is HttpRequestException or IOException or JsonException ||
                error is OperationCanceledException && !c.IsCancellationRequested) { problem = error; lost++; }
            finally { lane.Turn.Release(); }
            if (lost >= 3) break;
            if (attempt < tries) await Task.Delay(TimeSpan.FromSeconds(musicBrainz ? 1 : 2 * attempt), time, c).ConfigureAwait(false);
        }
        throw new SourceException($"{uri.Host} is not answering.", problem);
    }

    private long In(double seconds) => time.GetTimestamp() + (long)(seconds * time.TimestampFrequency);

    private static int? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) && int.TryParse(values.First(), out int value) ? value : null;
}

/// <summary>Reads answers without trusting their shape.</summary>
internal static class JsonReading
{
    internal static JsonNode? At(this JsonNode? node, params ReadOnlySpan<string> path)
    {
        foreach (string name in path) node = node is JsonObject row && row.TryGetPropertyValue(name, out var next) ? next : null;
        return node;
    }

    internal static string? Str(this JsonNode? node, params ReadOnlySpan<string> path) =>
        node.At(path) is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    internal static int? Int(this JsonNode? node, params ReadOnlySpan<string> path) =>
        node.At(path) is JsonValue value && value.TryGetValue(out int number) ? number : null;

    /// <summary>For numbers of songs, which no longer fit in an int.</summary>
    internal static long? Long(this JsonNode? node, params ReadOnlySpan<string> path) =>
        node.At(path) is JsonValue value && value.TryGetValue(out long number) ? number : null;

    internal static IEnumerable<JsonNode> Rows(this JsonNode? node, params ReadOnlySpan<string> path) =>
        node.At(path) is JsonArray rows ? rows.OfType<JsonNode>() : [];

    /// <summary>The year from a date such as 1984, 1984-05 or 1984-05-01.</summary>
    internal static int? Year(this JsonNode? node, params ReadOnlySpan<string> path) =>
        node.Str(path) is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), out int year) && year is > 1000 and < 3000 ? year : null;
}
