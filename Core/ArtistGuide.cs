using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>What is known about an artist. For a person, Began is the year of birth. Text is a short description, and Deezer the address of their page there.</summary>
public sealed record ArtistAbout(string Id, string? Type, string? From, int? Began, int? Ended, string? Text, DateOnly Checked, string? Deezer = null)
{
    /// <summary>For example: About Example: Group from Ghana, active since 1979. A short description. Null when the pick's row says it all already.</summary>
    public string? Line(Pick pick)
    {
        bool since = pick.Kind == PickKind.Artist && Type != "Person" && Began == pick.Year && Ended == null;
        var fresh = this with { From = From == pick.CountryName ? null : From, Began = since ? null : Began };
        return fresh is { From: null, Began: null, Ended: null, Text: null or "" } ? null : fresh.Line(pick.MainArtist ?? pick.ArtistName);
    }

    internal string Line(string name)
    {
        
        string? years = (Type == "Person", Began, Ended) switch
        {
            (true, { } born, { } died) => Words.Of("born in {year}, died in {end}", born, died),
            (true, { } born, null) => Words.Of("born in {year}", born),
            (true, null, { } died) => Words.Of("died in {year}", died),
            (false, { } began, { } ended) => Words.Of("active from {year} to {end}", began, ended),
            (false, { } began, null) => Words.Of("active since {year}", began),
            (false, null, { } ended) => Words.Of("active until {year}", ended),
            _ => null
        };
        string? who = (Type, From) switch
        {
            ("Person", null) => Words.Of("Artist"), ("Group", null) => Words.Of("Group"), ("Orchestra", null) => Words.Of("Orchestra"), ("Choir", null) => Words.Of("Choir"), (_, null) => null,
            ("Person", { } place) => Words.Of("Artist from {place}", Words.Place(place)), ("Group", { } place) => Words.Of("Group from {place}", Words.Place(place)),
            ("Orchestra", { } place) => Words.Of("Orchestra from {place}", Words.Place(place)), ("Choir", { } place) => Words.Of("Choir from {place}", Words.Place(place)),
            (_, { } place) => Words.Of("From {place}", Words.Place(place))
        };
        if (From == null && years == null) who = null;
        string facts = string.Join(", ", new[] { who, years }.OfType<string>());
        if (facts != "") facts = char.ToUpperInvariant(facts[0]) + facts[1..] + ".";
        string all = $"{facts} {Text}".Trim();
        return all == "" ? Words.Of("About {name}: nothing more is known yet.", name) : Words.Of("About {name}: {text}", name, all);
    }
}

/// <summary>Tells about artists, and where to start with their music.</summary>
public sealed class ArtistGuide(Http http, Library library, TimeProvider time, TimeSpan? patience = null)
{
    private const int DaysKept = 60, Songs = 5, Albums = 3;

    /// <summary>How long a last try may take while someone waits. The service it needs is often too busy.</summary>
    internal static readonly TimeSpan ExtraTime = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan CheckTime = TimeSpan.FromSeconds(8);
    private readonly TimeSpan patience = patience ?? TimeSpan.FromSeconds(30);
    private readonly Wiki wiki = new(http, time);
    private readonly Deezer deezer = new(http);
    private readonly ListenBrainz listenBrainz = new(http);
    private readonly MusicBrainz musicBrainz = new(http);

    // Answers with something still missing, kept only for a while so nobody is asked over and over.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (ArtistAbout About, DateTimeOffset Until)> partly = new();

    private readonly Dictionary<string, Task<ArtistMore?>> asking = [];
    private readonly Dictionary<string, DateTimeOffset> failed = [];

    /// <summary>What was looked up before, while it is recent enough.</summary>
    public ArtistAbout? Known(string id) => library.Artist(id) is { } about && Math.Abs(Today.DayNumber - about.Checked.DayNumber) <= DaysKept ? about : null;

    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <exception cref="SourceException">The service could not be reached.</exception>
    public async Task<ArtistAbout?> About(string id, CancellationToken c)
    {
        if (Placeholders.Lead([id]) || id.StartsWith(FreeMusic.Start, StringComparison.Ordinal)) return null;
        if (Known(id) is { } known) return known;
        if (partly.TryGetValue(id, out var part) && time.GetUtcNow() < part.Until) return part.About;
        var row = (await http.Json("https://api.listenbrainz.org/1/metadata/artist/?artist_mbids=" + Uri.EscapeDataString(id), c).ConfigureAwait(false)).Rows().FirstOrDefault();
        var about = new ArtistAbout(id, row.Str("type"), row.Str("area"), row.Int("begin_year"), row.Int("end_year"), null, Today,
            row.At("rels") is JsonObject links ? Platforms.Links(links.Select(link => link.Value.Str())).GetValueOrDefault("Deezer") : null);
        try { if (row.Str("rels", "wikidata") is { } item) about = about with { Text = await wiki.ArtistText(item[(item.LastIndexOf('/') + 1)..], c).ConfigureAwait(false) }; }
        catch (SourceException)
        {
            partly[id] = (about, time.GetUtcNow().AddMinutes(10));
            return about;
        }
        try { library.SaveArtist(about); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* It can be looked up again. */ }
        return about;
    }

    /// <summary>The artist's other names and their pages on other sites.</summary>
    /// <exception cref="SourceException">The service could not be reached.</exception>
    public async Task<ArtistMore?> More(string id, CancellationToken c)
    {
        if (Placeholders.Lead([id]) || !Guid.TryParse(id, out _)) return null;
        if (library.Pages(id) is { } known && Math.Abs(Today.DayNumber - known.Checked.DayNumber) <= DaysKept && known.Ai != null) return known;
        Task<ArtistMore?>? answer;
        lock (asking)
        {
            if (failed.TryGetValue(id, out var until) && time.GetUtcNow() < until) return library.Pages(id) ?? throw new SourceException("The music service was too busy a moment ago.");
            // Everyone who asks meanwhile waits for the same answer, also when the first one gives up.
            if (!asking.TryGetValue(id, out answer)) asking[id] = answer = Task.Run(() => AskMore(id), CancellationToken.None);
        }
        try { return await answer.WaitAsync(c).ConfigureAwait(false); }
        // What is known from before is better than nothing.
        catch (SourceException) when (library.Pages(id) != null) { return library.Pages(id); }
    }

    /// <summary>What is known about the artist and AI, without holding up new picks for long.</summary>
    public async Task<AiLevel> Ai(string id, CancellationToken c)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(CheckTime);
        try { return (await More(id, limit.Token).ConfigureAwait(false))?.Ai ?? AiLevel.None; }
        catch (SourceException) { return AiLevel.None; }
        // The answer is still saved when it comes, and the window shows it then.
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { return AiLevel.None; }
    }

    private async Task<ArtistMore?> AskMore(string id)
    {
        bool answered = false;
        try
        {
            var more = await LookUpMore(id).ConfigureAwait(false);
            answered = true;
            return more;
        }
        finally
        {
            lock (asking)
            {
                asking.Remove(id);
                if (answered) failed.Remove(id);
                else failed[id] = time.GetUtcNow().AddMinutes(10);
            }
        }
    }

    private async Task<ArtistMore> LookUpMore(string id)
    {
        var found = await musicBrainz.Artist(id, CancellationToken.None).ConfigureAwait(false);
        var more = new ArtistMore(id, found?.Names ?? [], found?.Sites ?? [], Today, found?.Ai ?? AiLevel.None);
        try { library.SavePages(more); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* It can be looked up again. */ }
        return more;
    }

    /// <summary>Every way to write this pick. For an artist, the title is that of the song that led to them.</summary>
    internal async Task<Spelling?> Spelled(Pick pick, CancellationToken c)
    {
        var names = pick.ArtistIds.Count == 0 ? null : (await More(pick.ArtistIds[0], c).ConfigureAwait(false))?.Names;
        string[] artists = [.. new[] { pick.ArtistName, pick.MainArtist }.OfType<string>().Concat(names ?? []).Distinct()];
        if (pick.Kind == PickKind.Artist) return pick.StartWith == null ? null : new([pick.StartWith], artists, []);
        var item = await musicBrainz.Spelled(pick.Kind, pick.Id, c).ConfigureAwait(false);
        return item == null && names == null ? null : new([.. (item?.Titles ?? []).Prepend(pick.Title).Distinct()], [.. artists.Concat(item?.Artists ?? []).Distinct()], [.. (item?.Codes ?? []).Concat(new[] { pick.Isrc }.OfType<string>()).Distinct()]);
    }

    /// <summary>The artist's most played songs, then their best liked albums. Empty when the artist is not certainly found.</summary>
    /// <exception cref="SourceException">The service could not be reached.</exception>
    public async Task<IReadOnlyList<Pick>> WhereToStart(Pick pick, LyricsChoice lyrics, CancellationToken c)
    {
        // Someone is waiting for this one, so it gives up long before the picking would.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(patience);
        try { return await Look(pick, lyrics, limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException error) when (!c.IsCancellationRequested) { throw new SourceException("The music services took too long.", error); }
    }

    private async Task<IReadOnlyList<Pick>> Look(Pick pick, LyricsChoice lyrics, CancellationToken c)
    {
        if (await Find(pick, c).ConfigureAwait(false) is not { } artist) return [];
        var songs = (await deezer.TopSongs(artist, c).ConfigureAwait(false)).Where(row => row.Int("artist", "id") == artist && Picker.LyricsFit(lyrics, Deezer.Label(row))).OrderByDescending(row => row.Int("rank") ?? 0);
        var albums = (await deezer.AlbumsOf(artist, c).ConfigureAwait(false)).Where(row => row.Str("record_type") == "album" && Picker.LyricsFit(lyrics, AlbumLabel(row))).OrderByDescending(row => row.Int("fans") ?? 0);
        return [.. Best(songs, Songs).Select(row => Make(PickKind.Song, row, Deezer.Label(row))), .. Best(albums, Albums).Select(row => Make(PickKind.Album, row, AlbumLabel(row)))];

        Pick Make(PickKind kind, JsonNode row, Explicitness label)
        {
            string name = pick.MainArtist ?? pick.ArtistName, what = kind == PickKind.Song ? "song" : "album";
            return new(kind, $"deezer-{what}-{row.Long("id")}", row.Str("title")!, name, [.. pick.ArtistIds.Take(1)], null, pick.GenreId, pick.GenreName, null,
                $"One of the best-known {what}s by {name}, going by listeners on Deezer.", null, label, Platforms.Links([row.Str("link")]), pick.GenreId == "" ? [] : [pick.GenreId],
                CountryCode: pick.CountryCode, CountryName: pick.CountryName);
        }
    }

    /// <summary>The main artist's own page on Deezer, when the music databases link to it.</summary>
    internal async Task<int?> LinkedTo(Pick pick, CancellationToken c)
    {
        if (pick.ArtistIds.Count == 0) return null;
        try { return Deezer.ArtistOn((await About(pick.ArtistIds[0], c).ConfigureAwait(false))?.Deezer); }
        catch (SourceException) { return null; }
    }

    // By the surest way first. A name alone is never enough.
    internal async Task<int?> Find(Pick pick, CancellationToken c)
    {
        // The music databases do not know the numbers of free music.
        if (pick.ArtistIds.Count == 0 || pick.ArtistIds[0].StartsWith(FreeMusic.Start, StringComparison.Ordinal)) return await deezer.ArtistOf(pick, c).ConfigureAwait(false);
        string id = pick.ArtistIds[0], name = pick.MainArtist ?? pick.ArtistName;
        if (Placeholders.Lead([id])) return null;
        if (await LinkedTo(pick, c).ConfigureAwait(false) is { } linked) return linked;
        if (await deezer.ArtistOf(pick, c).ConfigureAwait(false) is { } found) return found;
        foreach (string song in await listenBrainz.SongsBy(id, c).ConfigureAwait(false))
            if ((await deezer.Song(song, name, null, c, certain: true).ConfigureAwait(false)).Int("artist", "id") is { } through) return through;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(ExtraTime);
        try
        {
            // Something named after its artist could be by anyone of that name.
            return await Spelled(pick, limit.Token).ConfigureAwait(false) is { } names && !names.Titles.Any(names.Artist)
                ? (await deezer.Spelled(pick.Kind == PickKind.Album ? PickKind.Album : PickKind.Song, names, limit.Token).ConfigureAwait(false)).Int("artist", "id") : null;
        }
        catch (SourceException) { return null; }
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { return null; }
    }

    private static Explicitness AlbumLabel(JsonNode row) => row.At("explicit_lyrics")?.ToString() switch { "true" => Explicitness.Yes, "false" => Explicitness.No, _ => Explicitness.Unknown };

    // The same song is often there again as a live or deluxe version.
    private static IEnumerable<JsonNode> Best(IEnumerable<JsonNode> rows, int count) =>
        rows.Where(row => row.Str("title") != null && row.Long("id") != null).DistinctBy(row => Names.Key(Plain(row.Str("title")!))).Take(count);

    private static string Plain(string title)
    {
        int end = title.AsSpan(1..).IndexOfAny('(', '[') is var bracket and >= 0 ? bracket + 1 : title.Length;
        int dash = title.IndexOf(" - ", StringComparison.Ordinal);
        return title[..(dash > 0 ? Math.Min(dash, end) : end)];
    }
}
