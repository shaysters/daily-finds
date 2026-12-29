namespace DailyFinds;

internal sealed class FakeMusic : IMusicSource
{
    internal Func<string, int, int, IReadOnlyList<Candidate>> Genre = (_, _, _) => [];
    internal Func<string, AlbumFacts> Album = id => new(AlbumCheck.Good, "Album " + id, "Artist " + id, [new("artist-" + id, "Artist " + id, null)], 1991, []);
    internal Func<PickKind, string, Explicitness> Label = (_, _) => Explicitness.No;
    internal Func<int, IReadOnlyList<Hit>> Hits = _ => [];
    internal Func<Hit, Candidate?> Known = _ => null;
    internal Func<DateOnly, IReadOnlyList<AlbumOfDay>> OfDay = _ => [];
    internal Func<CountryAsk, IReadOnlyList<Candidate>> Country = _ => [];
    internal Func<FreeAsk, IReadOnlyList<FreeRelease>> Free = _ => [];
    internal Func<FreeRelease, IReadOnlyList<FreeTrack>> Tracks = _ => [];
    internal int Asked, FreeAsked;

    private static int next;
    internal static Candidate Item(string? id = null, int? year = 1991, string[]? tags = null, Credit[]? artists = null, string? song = null)
    {
        id ??= "x" + Interlocked.Increment(ref next);
        artists ??= [new("artist-" + id, "Artist " + id, null)];
        return new(id, song ?? "Song " + id, id, "Album " + id, string.Join(" & ", artists.Select(artist => artist.Name)), artists, year, null,
            new Dictionary<string, string>(), new Dictionary<string, string>(), tags ?? []);
    }

    /// <summary>Always finds something new, for every genre.</summary>
    internal static FakeMusic Endless() => new() { Genre = (_, _, _) => [Item(), Item(), Item()] };

    public Task<IReadOnlyList<Candidate>> ByGenre(string genre, int from, int to, int count, CancellationToken c) { Asked++; return Run(() => Genre(genre, from, to)); }
    public Task<IReadOnlyList<Candidate>> ByCountry(CountryAsk ask, CancellationToken c) => Run(() => Country(ask));
    public Task<AlbumFacts> CheckAlbum(string id, CancellationToken c) => Run(() => Album(id));
    public Task<IReadOnlyList<AlbumOfDay>> OnThisDay(DateOnly date, CancellationToken c) => Run(() => OfDay(date));
    public Task<string?> GenreText(string title, CancellationToken c) => Task.FromResult<string?>("About " + title);
    public Task<IReadOnlyList<Hit>> HitsOf(int year, CancellationToken c) => Run(() => Hits(year));
    public Task<Candidate?> Identify(Hit hit, CancellationToken c) => Run(() => Known(hit));
    public Task<Details> Details(PickKind kind, string title, string artist, string? isrc, CancellationToken c) =>
        Task.FromResult(new Details(Label(kind, title), new Dictionary<string, string>(), new Dictionary<string, string>()));

    public Task<IReadOnlyList<FreeRelease>> FreeReleases(FreeAsk ask, CancellationToken c) { FreeAsked++; return Run(() => Free(ask)); }
    public Task<IReadOnlyList<FreeTrack>> FreeTracks(FreeRelease release, CancellationToken c) => Run(() => Tracks(release));

    private static async Task<T> Run<T>(Func<T> answer) { await Task.Yield(); return answer(); }
}
