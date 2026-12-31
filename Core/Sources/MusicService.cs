namespace DailyFinds;

/// <summary>All the music services behind one door.</summary>
public sealed class MusicService(Http http, TimeProvider? time = null) : IMusicSource
{
    private readonly ListenBrainz listenBrainz = new(http);
    private readonly MusicBrainz musicBrainz = new(http);
    private readonly Wiki wiki = new(http, time ?? TimeProvider.System);
    private readonly Deezer deezer = new(http);
    private readonly Itunes itunes = new(http);
    private readonly Archive archive = new(http);

    public async Task<IReadOnlyList<Candidate>> ByGenre(string genre, int popularFrom, int popularTo, int count, CancellationToken c)
    {
        string[] found = await listenBrainz.Radio(genre, popularFrom, popularTo, count, c).ConfigureAwait(false);
        if (found.Length == 0 && popularFrom == 0 && popularTo == 100)
            try { found = await musicBrainz.ByTag(genre, count, c).ConfigureAwait(false); }
            catch (SourceException) { /* A second opinion only. */ }
        return await listenBrainz.Describe(found, genre, c).ConfigureAwait(false);
    }

    private static bool Fits(Popularity popularity, int listeners) => popularity switch
    {
        Popularity.HiddenGems => listeners < HiddenListeners,
        Popularity.WellKnown => listeners >= KnownListeners,
        _ => true
    };

    // ListenBrainz has a few hundred thousand listeners worldwide. Local acts usually have well under a hundred there.
    private const int LocalListeners = 100, HiddenListeners = 1000, KnownListeners = 1000;

    public async Task<IReadOnlyList<Candidate>> ByCountry(CountryAsk ask, CancellationToken c)
    {
        CountryArtist[] artists;
        Dictionary<string, System.Text.Json.Nodes.JsonNode> releases;
        if (ask.Country.IsLanguage) (artists, releases) = await musicBrainz.InLanguage(ask, c).ConfigureAwait(false);
        else
        {
            artists = await musicBrainz.ArtistsOf(ask, c).ConfigureAwait(false);
            releases = await musicBrainz.ReleasesBy(artists, ask, c).ConfigureAwait(false);
        }
        var heard = await listenBrainz.Listeners(releases.Keys, c).ConfigureAwait(false);
        bool Local(string artist) => heard[artist] < LocalListeners;
        // The service always lists them in the same order. Another start each time lets everyone have a turn.
        string[] turn = [.. releases.Keys];
        int from = (int)(ask.Start * turn.Length);
        var usable = turn.Skip(from).Concat(turn.Take(from)).Where(heard.ContainsKey).Where(artist => (ask.LocalFirst != null || !Local(artist)) && Fits(ask.Popularity, heard[artist])).OrderBy(artist => Local(artist) != (ask.LocalFirst == true)).Take(25).ToArray();
        var found = await musicBrainz.MusicOn([.. usable.Select(artist => releases[artist])], artists.ToDictionary(artist => artist.Credit.Id), ask, c).ConfigureAwait(false);
        found = [.. found.Select(item => item with { Local = heard.TryGetValue(item.Artists[0].Id, out int count) && count < LocalListeners })];
        if (ask.Kind == PickKind.Album) return found;
        try
        {
            // The same songs with their links, exact year and more genres, where those are known.
            var full = (await listenBrainz.Describe([.. found.Select(item => item.RecordingId)], null, c).ConfigureAwait(false)).ToDictionary(item => item.RecordingId);
            return [.. found.Select(item => !full.TryGetValue(item.RecordingId, out var more) ? item : item with
            {
                SongYear = more.SongYear ?? item.SongYear, Isrc = item.Isrc ?? more.Isrc, SongLinks = more.SongLinks,
                ArtistLinks = more.Artists[0].Id == item.Artists[0].Id ? more.ArtistLinks : item.ArtistLinks, Tags = [.. item.Tags.Concat(more.Tags).Distinct()]
            })];
        }
        catch (SourceException) { return found; }
    }

    public Task<AlbumFacts> CheckAlbum(string albumId, CancellationToken c) => musicBrainz.CheckAlbum(albumId, c);
    public Task<IReadOnlyList<AlbumOfDay>> OnThisDay(DateOnly date, CancellationToken c) => wiki.OnThisDay(date, c);
    public Task<string?> GenreText(string wikiTitle, CancellationToken c) => wiki.GenreText(wikiTitle, c);
    public Task<IReadOnlyList<Hit>> HitsOf(int year, CancellationToken c) => wiki.HitsOf(year, c);

    public Task<IReadOnlyList<FreeRelease>> FreeReleases(FreeAsk ask, CancellationToken c) => archive.Releases(ask, c);
    public Task<IReadOnlyList<FreeTrack>> FreeTracks(FreeRelease release, CancellationToken c) => archive.Tracks(release, c);

    public async Task<Candidate?> Identify(Hit hit, CancellationToken c)
    {
        if (await musicBrainz.Identify(hit, c).ConfigureAwait(false) is not { } match) return null;
        var item = (await listenBrainz.Describe([match.Recording], null, c).ConfigureAwait(false)).FirstOrDefault();
        if (item == null) return null;
        if (item.AlbumId.Length == 0) item = item with { AlbumId = match.AlbumId, Album = match.Album };
        return item with { SongYear = item.SongYear is { } year && year <= hit.Year ? year : hit.Year };
    }

    public async Task<Details> Details(PickKind kind, string title, string artist, string? isrc, CancellationToken c)
    {
        var label = Explicitness.Unknown;
        var links = new List<string?>();
        var artistLinks = new List<string?>();
        try
        {
            var item = kind == PickKind.Album ? await deezer.Album(title, artist, c).ConfigureAwait(false) : await deezer.Song(title, artist, isrc, c).ConfigureAwait(false);
            label = Deezer.Label(item);
            links.Add(item.Str("link"));
            artistLinks.Add(item.Str("artist", "link") ?? (item.At("artist", "id") is { } id ? "https://www.deezer.com/artist/" + id : null));
        }
        catch (SourceException) { }
        if (label == Explicitness.Unknown)
            try
            {
                var item = await itunes.Find(kind, title, artist, c).ConfigureAwait(false);
                label = Itunes.Label(kind, item);
                links.Add(item.Str(kind == PickKind.Album ? "collectionViewUrl" : "trackViewUrl"));
                artistLinks.Add(item.Str("artistViewUrl"));
            }
            catch (SourceException) { }
        return new(label, Platforms.Links(links), Platforms.Links(artistLinks));
    }
}
