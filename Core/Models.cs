using System.Collections.Immutable;

namespace DailyFinds;

public enum PickKind { Song, Artist, Album }
public enum Popularity { HiddenGems, Balanced, WellKnown, RadioHits }
public enum LyricsChoice { Any, NonExplicitOnly, ExplicitOnly }
public enum Explicitness { No, Yes, Unknown }
public enum BlockTarget { Song, Album, Artist, Genre }

/// <summary>One thing to discover. For an artist, Id is the artist and Title equals ArtistName. ArtistIds starts with the main artist. StartWith is the song that led to an artist. MainArtist is set when ArtistName covers several people. The country is set when the pick was found through its country. Free is set when the whole song can be played in the app.</summary>
public sealed record Pick(PickKind Kind, string Id, string Title, string ArtistName, IReadOnlyList<string> ArtistIds, int? Year,
    string GenreId, string GenreName, string? GenreText, string Reason, string? Isrc, Explicitness Explicitness,
    IReadOnlyDictionary<string, string> Links, IReadOnlyList<string> TagGenreIds, string? StartWith = null, string? MainArtist = null, string? CountryCode = null, string? CountryName = null, AiLevel Ai = AiLevel.None, FreeMusic? Free = null);

public sealed record DayPicks(DateOnly Date, bool Surprise, IReadOnlyList<PickKind> Wanted, IReadOnlyList<Pick> Picks,
    Pick? OnThisDay, bool OnThisDayDone, bool OnThisDayOff = false)
{
    public IEnumerable<PickKind> Missing() => Wanted.Where(kind => Picks.All(pick => pick.Kind != kind));
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Complete => OnThisDayDone && !Missing().Any();
}

/// <param name="Shown">Whether another device, where that day began earlier, has shown it already.</param>
public sealed record Prepared(string Fingerprint, DayPicks Day, bool Shown = false);

/// <param name="From">Who sent it, or null for one the user found.</param>
public sealed record Find(Pick Pick, DateOnly Found, string Note, string? From = null);

/// <summary>Wider adds collaborations for an artist, or subgenres for a genre. ListedUnder adds music found through other genres.</summary>
public sealed record Block(BlockTarget Target, string Id, string Name, bool Wider = false, bool ListedUnder = false)
{
    private string Heading => Target switch { BlockTarget.Song => Words.Of("Song"), BlockTarget.Album => Words.Of("Album"), BlockTarget.Artist => Words.Of("Artist"), _ => Words.Of("Genre") };
    [System.Text.Json.Serialization.JsonIgnore]
    public string Text => string.Join(", ", new[] { $"{Heading}: {Name}", !Wider ? "" : Target == BlockTarget.Genre ? Words.Of("with subgenres") : Words.Of("with collaborations"), ListedUnder ? Words.Of("and music listed under it") : "" }.Where(part => part != ""));
}

public sealed record Choices(IReadOnlyList<PickKind> Kinds, bool AllGenres, ImmutableHashSet<string> GenreIds,
    ImmutableHashSet<int> Eras, Popularity Popularity, LyricsChoice Lyrics, ImmutableHashSet<DayOfWeek> SurpriseOn,
    bool AllCountries, ImmutableHashSet<string> CountryCodes, bool LocalArtists, bool NativeLanguage, IReadOnlyList<string> Platforms,
    string DefaultPlatform, bool ShowStreak, bool Notify, bool StartWithWindows, AppearanceMode Appearance,
    // Last, with a default, so choices saved before it existed can still be read.
    TimeOnly NewDayAt = default, bool CheckUpdates = true, bool InstallUpdates = false, string SenderName = "", AiChoice Ai = AiChoice.Warn, OnClose Closing = OnClose.Ask, FreeChoice Free = FreeChoice.LeaveOut, bool OnThisDay = true)
{
    /// <summary>Era 0 is everything before 1950. Others are the decade's first year.</summary>
    public static IReadOnlyList<int> EveryEra { get; } = [0, 1950, 1960, 1970, 1980, 1990, 2000, 2010, 2020];

    public static Choices Default { get; } = new([PickKind.Song, PickKind.Artist, PickKind.Album], true, [], [.. EveryEra],
        Popularity.Balanced, LyricsChoice.Any, [], true, [], true, false, ["YouTube"], "YouTube", true, false, false, AppearanceMode.System);

    /// <summary>What still needs choosing before anything can be found, or null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Problem =>
        Kinds.Count == 0 ? Words.Of("Choose at least one of song, artist or album.") :
        !AllGenres && GenreIds.IsEmpty ? Words.Of("Choose at least one genre.") :
        !AllCountries && CountryCodes.IsEmpty ? Words.Of("Choose at least one country.") :
        Eras.IsEmpty ? Words.Of("Choose at least one era.") :
        Platforms.Count == 0 ? Words.Of("Choose at least one platform.") : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool AllEras => EveryEra.All(Eras.Contains);

    public static int EraOf(int year) => year < 1950 ? 0 : year / 10 * 10;
}
