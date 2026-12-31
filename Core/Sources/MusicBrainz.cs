using System.Text.Json.Nodes;

namespace DailyFinds;

internal sealed record CountryArtist(Credit Credit, IReadOnlyList<string> Tags);

internal sealed class MusicBrainz(Http http)
{
    private static readonly HashSet<string> Allowed = ["Soundtrack", "Mixtape/Street", "Spokenword", "Audio drama"];

    internal async Task<AlbumFacts> CheckAlbum(string id, CancellationToken c)
    {
        JsonNode? album;
        try { album = await http.Json($"https://musicbrainz.org/ws/2/release-group/{Uri.EscapeDataString(id)}?inc=artist-credits+tags&fmt=json", c).ConfigureAwait(false); }
        catch (SourceException) { return new(AlbumCheck.Unknown); }
        if (album.Str("title") is not { } title) return new(AlbumCheck.Rejected);
        bool good = album.Str("primary-type") is "Album" or "EP" && album.Rows("secondary-types").All(kind => Allowed.Contains(kind.Str() ?? ""));
        var credits = album.Rows("artist-credit").ToArray();
        var artists = credits.Where(credit => credit.Str("artist", "id") != null)
            .Select(credit => new Credit(credit.Str("artist", "id")!, credit.Str("artist", "name") ?? "", null)).ToArray();
        if (Placeholders.Lead(artists.Select(artist => artist.Id))) good = false;
        return new(good ? AlbumCheck.Good : AlbumCheck.Rejected, title, Credited(credits), artists, album.Year("first-release-date"),
            [.. album.Rows("tags").OrderByDescending(tag => tag.Int("count") ?? 0).Select(tag => tag.Str("name")).OfType<string>()]);
    }

    /// <summary>The artist's names and pages, and whether they are AI. Null when there is no such artist.</summary>
    internal async Task<(IReadOnlyList<string> Names, IReadOnlyList<Site> Sites, AiLevel Ai)?> Artist(string id, CancellationToken c) =>
        await http.Json($"https://musicbrainz.org/ws/2/artist/{Uri.EscapeDataString(id)}?inc=aliases+url-rels+tags&fmt=json", c).ConfigureAwait(false) is { } artist ? (Written(artist), Sites.Read(artist.Rows("relations")), AiMusic.Read(artist)) : null;

    /// <summary>The other ways a song or album is written, and its codes.</summary>
    internal async Task<Spelling?> Spelled(PickKind kind, string id, CancellationToken c)
    {
        if (kind == PickKind.Artist || !Guid.TryParse(id, out _)) return null;
        string what = kind == PickKind.Song ? "recording" : "release-group", more = kind == PickKind.Song ? "isrcs" : "releases";
        if (await http.Json($"https://musicbrainz.org/ws/2/{what}/{id}?inc={more}+aliases+artist-credits&fmt=json", c).ConfigureAwait(false) is not { } item) return null;
        var credits = item.Rows("artist-credit").ToArray();
        return new([.. Spelling.Written(item.Str("title"), null, item.Rows("aliases").Select(alias => alias.Str("name")).Concat(item.Rows("releases").Select(release => release.Str("title"))))],
            [.. new[] { Credited(credits) }.Concat(credits.Take(1).SelectMany(credit => Written(credit.At("artist")).Append(credit.Str("name") ?? ""))).Where(name => name != "").Distinct()],
            [.. item.Rows("isrcs").Select(code => code.Str()).OfType<string>()]);
    }

    private static IReadOnlyList<string> Written(JsonNode? artist) => Spelling.Written(artist.Str("name"), artist.Str("sort-name"), artist.Rows("aliases").Select(alias => alias.Str("name")));

    internal async Task<string[]> ByTag(string genre, int count, CancellationToken c)
    {
        var answer = await Search($"tag:\"{Quoted(genre)}\"", count, c).ConfigureAwait(false);
        return [.. answer.Rows("recordings").Select(row => row.Str("id")).OfType<string>()];
    }

    /// <summary>The recording behind a chart entry, and a real album it appeared on, if any.</summary>
    internal async Task<(string Recording, string AlbumId, string Album)?> Identify(Hit hit, CancellationToken c)
    {
        var answer = await Search($"recording:\"{Quoted(hit.Title)}\" AND artist:\"{Quoted(hit.Artist)}\"", 50, c).ConfigureAwait(false);
        var matches = answer.Rows("recordings").Where(row => row.Str("id") != null && Names.Same(row.Str("title"), hit.Title) && row.Str("disambiguation")?.Contains("live", StringComparison.OrdinalIgnoreCase) != true
            && (Names.Same(Credited(row.Rows("artist-credit")), hit.Artist) || Names.Same(row.Rows("artist-credit").FirstOrDefault().Str("artist", "name"), hit.Artist))).ToArray();
        if (matches.Length == 0) return null;
        string best = matches.MaxBy(row => row.Rows("releases").Count())!.Str("id")!;
        var albums = matches.SelectMany(row => row.Rows("releases").ToArray())
            .Where(release => release.Str("release-group", "primary-type") is "Album" or "EP" && !release.Rows("release-group", "secondary-types").Any() && release.Str("release-group", "id") != null)
            .OrderBy(release => release.Str("date") ?? "9999", StringComparer.Ordinal).ToArray();
        if (albums.Length > 0)
            return (best, albums[0].Str("release-group", "id")!, albums[0].Str("release-group", "title") ?? "");
        return (best, "", "");
    }

    internal async Task<CountryArtist[]> ArtistsOf(CountryAsk ask, CancellationToken c)
    {
        string whole = Country.Whole(ask.Country.Code), query = "country:" + whole;
        var areas = ask.Country.Areas;
        if (areas != null) query += $" AND ({string.Join(" OR ", areas.Select(area => $"area:\"{Quoted(area)}\" OR beginarea:\"{Quoted(area)}\""))})";
        if (ask.Genres.Count > 0) query += $" AND tag:({string.Join(" OR ", ask.Genres.Select(genre => $"\"{Quoted(genre)}\""))})";
        // Searches never reach past the first 500 results, and list the best known first. A slice of the artist ids reaches everyone.
        int size = ask.Country.Size, slices = 1;
        double start = ask.Start;
        if (ask.LocalFirst == true && ask.Genres.Count == 0)
        {
            int digits = 0;
            for (; size / slices > 400; digits++) slices *= 16;
            if (digits > 0)
            {
                int slice = Math.Min(slices - 1, (int)(start * slices));
                query += $" AND arid:{slice.ToString("x" + digits)}*";
                start = start * slices - slice;
            }
        }
        int skip = ask.Genres.Count > 0 ? 0 : Skip(size / slices);
        var answer = await Search(query, 100, c, "artist", skip).ConfigureAwait(false);
        int count = answer.Int("count") ?? 0;
        if (Skip(count) is var better && (ask.Genres.Count > 0 && better > 0 || skip >= count && count > 0))
            answer = await Search(query, 100, c, "artist", better).ConfigureAwait(false);
        return [.. answer.Rows("artists").Where(row => row.Str("id") != null && row.Str("name") != null && row.Str("country") == whole && Here(row))
            .Select(Artist).DistinctBy(artist => artist.Credit.Id)];

        // A search for Perth also finds East Perth.
        bool Here(JsonNode row) => areas == null || areas.Any(area => Names.Same(row.Str("area", "name"), area) || Names.Same(row.Str("begin-area", "name"), area));
        int Skip(int all) => (int)(Math.Clamp(all - 100, 0, 400) * start);
    }

    // Filed under a language by mistake. In a small language one of these would come up often.
    private static readonly HashSet<(string Language, string Artist)> Mistaken = [("liv", "Pearl Jam"), ("lld", "Baladino"), ("lld", "Bola de Nieve"), ("arg", "Lalo Schifrin"), ("cre", "Ney Évora"), ("moe", "YamikaDesu"), ("rom", "ROSALÍA"), ("epo", "Sonic Youth")];

    /// <summary>Artists with something in this language, wherever they are from, and one such release of each.</summary>
    internal async Task<(CountryArtist[] Artists, Dictionary<string, JsonNode> Releases)> InLanguage(CountryAsk ask, CancellationToken c)
    {
        string query = $"lang:({string.Join(" OR ", ask.Country.Languages)}) AND primarytype:({(ask.Kind == PickKind.Album ? "album OR ep" : "album OR ep OR single")})";
        // Searches never reach past the first 500 results.
        int skip = Skip(ask.Country.Size);
        var answer = await Search(query, 100, c, "release", skip).ConfigureAwait(false);
        if (answer.Int("count") is > 0 and var count && skip >= count) answer = await Search(query, 100, c, "release", Skip(count)).ConfigureAwait(false);
        var releases = answer.Rows("releases")
            .Where(row => row.Str("id") != null && row.Str("release-group", "id") != null && MainArtist(row) is { } main && !Placeholders.Lead([main])
                && row.Str("text-representation", "language") is { } language && ask.Country.Languages.Contains(language)
                && !row.Rows("artist-credit").Any(credit => Mistaken.Contains((language, credit.Str("artist", "name") ?? "")))
                && row.Rows("release-group", "secondary-types").All(kind => kind.Str() is "Soundtrack" or "Mixtape/Street"))
            .GroupBy(row => MainArtist(row)!).ToDictionary(group => group.Key, group => group.ElementAt((int)(ask.Start * group.Count())));
        if (releases.Count == 0) return ([], []);
        string who = $"arid:({string.Join(" OR ", releases.Keys)})";
        if (ask.Genres.Count > 0) who += $" AND tag:({string.Join(" OR ", ask.Genres.Select(genre => $"\"{Quoted(genre)}\""))})";
        var artists = (await Search(who, 100, c, "artist").ConfigureAwait(false)).Rows("artists")
            .Where(row => row.Str("id") is { } id && row.Str("name") != null && releases.ContainsKey(id)).Select(Artist).DistinctBy(artist => artist.Credit.Id).ToArray();
        return (artists, releases.Where(pair => artists.Any(artist => artist.Credit.Id == pair.Key)).ToDictionary());

        int Skip(int all) => (int)(Math.Clamp(all - 100, 0, 400) * ask.Start);
    }

    private static CountryArtist Artist(JsonNode row) => new(new(row.Str("id")!, row.Str("name")!, row.Str("type") == "Group" ? row.Year("life-span", "begin") : null),
        [.. row.Rows("tags").OrderByDescending(tag => tag.Int("count") ?? 0).Select(tag => tag.Str("name")).OfType<string>()]);

    /// <summary>What these artists released, at most one for each, by artist.</summary>
    internal async Task<Dictionary<string, JsonNode>> ReleasesBy(IReadOnlyList<CountryArtist> artists, CountryAsk ask, CancellationToken c)
    {
        if (artists.Count == 0) return [];
        string query = $"arid:({string.Join(" OR ", artists.Select(artist => artist.Credit.Id))}) AND primarytype:({(ask.Kind == PickKind.Album ? "album OR ep" : "album OR ep OR single")})";
        if (ask.Native) query += $" AND lang:({string.Join(" OR ", ask.Country.Languages)})";
        var answer = await Search(query, 100, c, "release").ConfigureAwait(false);
        // One answer holds 100 releases at most. Without another look, the artists further on would never have a turn.
        if (Math.Min(answer.Int("count") ?? 0, 500) - 100 is > 0 and var more && (int)((more + 1) * ask.Start) is > 0 and var skip)
            answer = await Search(query, 100, c, "release", skip).ConfigureAwait(false);
        return answer.Rows("releases")
            .Where(row => row.Str("id") != null && row.Str("release-group", "id") != null && MainArtist(row) != null
                && row.Rows("release-group", "secondary-types").All(kind => kind.Str() is "Soundtrack" or "Mixtape/Street")
                && (!ask.Native || ask.Country.Languages.Contains(row.Str("text-representation", "language") ?? "")))
            .GroupBy(row => MainArtist(row)!).Where(group => artists.Any(artist => artist.Credit.Id == group.Key))
            .ToDictionary(group => group.Key, group => group.ElementAt((int)(ask.Start * group.Count())));
    }

    /// <summary>The albums themselves, or a song from each release.</summary>
    internal async Task<Candidate[]> MusicOn(IReadOnlyList<JsonNode> releases, IReadOnlyDictionary<string, CountryArtist> known, CountryAsk ask, CancellationToken c)
    {
        if (releases.Count == 0) return [];
        if (ask.Kind == PickKind.Album) return [.. releases.Select(row => Read(row, row, "", "", null, known))];
        var songs = (await Search($"reid:({string.Join(" OR ", releases.Select(row => row.Str("id")))})", 100, c).ConfigureAwait(false)).Rows("recordings")
            .Where(row => row.Str("id") != null && row.Str("title") != null && MainArtist(row) is { } main && known.ContainsKey(main)).ToArray();
        return [.. songs.GroupBy(row => MainArtist(row)!).Select(group => group.ElementAt((int)(ask.Start * group.Count()))).Select(row => Read(row,
            row.Rows("releases").FirstOrDefault(), row.Str("id")!, row.Str("title")!, row.Rows("isrcs").Select(isrc => isrc.Str()).FirstOrDefault(isrc => isrc != null), known))];
    }

    internal static string? MainArtist(JsonNode row) => row.Rows("artist-credit").FirstOrDefault().Str("artist", "id");

    private static Candidate Read(JsonNode row, JsonNode? release, string song, string title, string? isrc, IReadOnlyDictionary<string, CountryArtist> known)
    {
        var credits = row.Rows("artist-credit").ToArray();
        string main = MainArtist(row)!;
        Credit[] people = [known[main].Credit, .. credits.Skip(1).Where(credit => credit.Str("artist", "id") != null)
            .Select(credit => new Credit(credit.Str("artist", "id")!, credit.Str("artist", "name") ?? credit.Str("name") ?? "", null))];
        return new(song, title, release.Str("release-group", "id") ?? "", release.Str("release-group", "title") ?? release.Str("title") ?? "", Credited(credits), people,
            row.Year("first-release-date") ?? release.Year("date"), isrc, new Dictionary<string, string>(), new Dictionary<string, string>(), known[main].Tags);
    }

    private Task<JsonNode?> Search(string query, int count, CancellationToken c, string what = "recording", int skip = 0) =>
        http.Json($"https://musicbrainz.org/ws/2/{what}?query={Uri.EscapeDataString(query)}&limit={count}{(skip > 0 ? "&offset=" + skip : "")}&fmt=json", c);

    private static string Quoted(string text) => text.Replace("\\", " ").Replace("\"", " ");

    private static string Credited(IEnumerable<JsonNode> credits) => string.Concat(credits.Select(credit =>
        (credit.Str("name") ?? credit.Str("artist", "name")) + (credit.At("joinphrase")?.ToString() ?? ""))).Trim();
}
