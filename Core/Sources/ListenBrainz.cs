using System.Text.Json.Nodes;

namespace DailyFinds;

internal sealed class ListenBrainz(Http http)
{

    internal async Task<string[]> Radio(string genre, int from, int to, int count, CancellationToken c)
    {
        var rows = await http.Json($"https://api.listenbrainz.org/1/lb-radio/tags?tag={Uri.EscapeDataString(genre)}&pop_begin={from}&pop_end={to}&count={count}", c).ConfigureAwait(false);
        return [.. rows.Rows().Select(row => row.Str("recording_mbid")).OfType<string>().Distinct()];
    }

    /// <summary>A few songs that are certainly by this artist.</summary>
    internal async Task<string[]> SongsBy(string artist, CancellationToken c)
    {
        var rows = await http.Json($"https://api.listenbrainz.org/1/lb-radio/artist/{Uri.EscapeDataString(artist)}?mode=easy&max_similar_artists=1&max_recordings_per_artist=6&pop_begin=0&pop_end=100", c).ConfigureAwait(false);
        string[] own = [.. rows.Rows(artist).Select(row => row.Str("recording_mbid")).OfType<string>().Distinct().Take(6)];
        return own.Length == 0 ? [] : [.. (await Describe(own, null, c).ConfigureAwait(false)).Where(item => item.Artists[0].Id == artist).Select(item => item.Song).Distinct()];
    }

    /// <summary>How many people are known to have listened to each artist. Zero when none are.</summary>
    internal async Task<Dictionary<string, int>> Listeners(IReadOnlyCollection<string> artists, CancellationToken c)
    {
        var found = artists.ToDictionary(id => id, _ => 0);
        if (artists.Count == 0) return found;
        var ids = new JsonArray([.. artists.Select(id => (JsonNode)id)]);
        var answer = await http.Json("https://api.listenbrainz.org/1/popularity/artist", c, json: new JsonObject { ["artist_mbids"] = ids }.ToJsonString()).ConfigureAwait(false);
        foreach (var row in answer.Rows())
            if (row.Str("artist_mbid") is { } id && found.ContainsKey(id)) found[id] = row.Int("total_user_count") ?? 0;
        return found;
    }

    /// <summary>Full details, in the order asked. Music only loosely tagged with the genre is left out when better matches exist.</summary>
    internal async Task<Candidate[]> Describe(IReadOnlyCollection<string> recordings, string? genre, CancellationToken c)
    {
        var rows = new List<KeyValuePair<string, JsonNode?>>();
        // The service fails when asked about many more at once.
        foreach (string[] some in recordings.Chunk(50))
            if (await http.Json($"https://api.listenbrainz.org/1/metadata/recording/?recording_mbids={string.Join(',', some.Select(Uri.EscapeDataString))}&inc=artist+tag+release", c).ConfigureAwait(false) is JsonObject answer) rows.AddRange(answer);
        var found = rows.Select(row => (Item: Read(row.Key, row.Value), Fits: genre != null && Fits(row.Value, genre))).Where(row => row.Item != null).ToArray();
        return [.. (found.Any(row => row.Fits) ? found.Where(row => row.Fits) : found).Select(row => row.Item!)];
    }

    private static Candidate? Read(string id, JsonNode? row)
    {
        string? song = row.Str("recording", "name"), artistName = row.Str("artist", "name");
        var people = row.Rows("artist", "artists").Where(artist => artist.Str("artist_mbid") != null && artist.Str("name") != null).ToArray();
        if (song == null || artistName == null || Placeholders.Lead(people.Select(artist => artist.Str("artist_mbid")))) return null;
        var tags = new[] { "recording", "release_group", "artist" }.SelectMany(level => row.Rows("tag", level))
            .GroupBy(tag => tag.Str("tag")).Where(group => group.Key != null).OrderByDescending(group => group.Max(tag => tag.Int("count") ?? 0)).Select(group => group.Key!);
        return new(id, song, row.Str("release", "release_group_mbid") ?? "", row.Str("release", "name") ?? "", artistName,
            [.. people.Select(artist => new Credit(artist.Str("artist_mbid")!, artist.Str("name")!, artist.Str("type") == "Person" ? null : artist.Int("begin_year")))],
            row.Year("recording", "first_release_date"), row.Rows("recording", "isrcs").Select(isrc => isrc.Str()).FirstOrDefault(isrc => isrc != null),
            Platforms.Links(row.Rows("recording", "url_rels").Select(link => link.Str("url"))),
            Platforms.Links(row.At("artist", "artists") is JsonArray { Count: > 0 } all && all[0].At("rels") is JsonObject links ? links.Select(link => link.Value.Str()) : []),
            [.. tags]);
    }

    private static bool Fits(JsonNode? row, string genre) => new[] { "recording", "release_group", "artist" }.Any(level =>
    {
        var tags = row.Rows("tag", level).ToArray();
        int wanted = tags.Where(tag => Names.Same(tag.Str("tag"), genre)).Select(tag => tag.Int("count") ?? 0).DefaultIfEmpty().Max();
        return wanted > 0 && wanted * 4 >= tags.Max(tag => tag.Int("count") ?? 0);
    });
}
