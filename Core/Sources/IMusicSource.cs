namespace DailyFinds;

public sealed record Credit(string Id, string Name, int? Began);

/// <summary>A piece of music that could become a pick. AlbumId may be empty. Local means the artist has few known listeners.</summary>
public sealed record Candidate(string RecordingId, string Song, string AlbumId, string Album, string ArtistName, IReadOnlyList<Credit> Artists,
    int? SongYear, string? Isrc, IReadOnlyDictionary<string, string> SongLinks, IReadOnlyDictionary<string, string> ArtistLinks, IReadOnlyList<string> Tags, bool Local = false);

/// <param name="Genres">Empty for any genre, and for artists with none listed.</param>
/// <param name="LocalFirst">Artists with few known listeners first, or last. Null leaves them out.</param>
/// <param name="Native">Only music titled in one of the country's own languages.</param>
/// <param name="Start">Where in a long list to look, from 0 to 1.</param>
public sealed record CountryAsk(Country Country, PickKind Kind, IReadOnlyList<string> Genres, bool? LocalFirst, bool Native, Popularity Popularity, double Start);

public enum AlbumCheck { Good, Rejected, Unknown }

public sealed record AlbumFacts(AlbumCheck Check, string Title = "", string ArtistName = "", IReadOnlyList<Credit>? Artists = null,
    int? Year = null, IReadOnlyList<string>? Tags = null);

public sealed record AlbumOfDay(string AlbumId, string Title, string Artist, int Year);

public sealed record Hit(int Year, string Title, string Artist);

/// <summary>What the listening services say about one song or album.</summary>
public sealed record Details(Explicitness Explicitness, IReadOnlyDictionary<string, string> Links, IReadOnlyDictionary<string, string> ArtistLinks);

/// <summary>A music service could not be reached or kept refusing.</summary>
public sealed class SourceException(string message, Exception? inner = null) : Exception(message, inner);

public interface IMusicSource
{
    Task<IReadOnlyList<Candidate>> ByGenre(string genre, int popularFrom, int popularTo, int count, CancellationToken c);
    Task<IReadOnlyList<Candidate>> ByCountry(CountryAsk ask, CancellationToken c);
    Task<AlbumFacts> CheckAlbum(string albumId, CancellationToken c);
    Task<IReadOnlyList<AlbumOfDay>> OnThisDay(DateOnly date, CancellationToken c);
    Task<string?> GenreText(string wikiTitle, CancellationToken c);
    Task<IReadOnlyList<Hit>> HitsOf(int year, CancellationToken c);
    Task<Candidate?> Identify(Hit hit, CancellationToken c);
    /// <summary>Music that is free to use.</summary>
    Task<IReadOnlyList<FreeRelease>> FreeReleases(FreeAsk ask, CancellationToken c);
    Task<IReadOnlyList<FreeTrack>> FreeTracks(FreeRelease release, CancellationToken c);
    /// <summary>Never fails: when a service is out of reach, the answer is simply unknown.</summary>
    Task<Details> Details(PickKind kind, string title, string artist, string? isrc, CancellationToken c);
}
