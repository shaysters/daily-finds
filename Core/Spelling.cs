namespace DailyFinds;

/// <summary>The ways a song or album, and its artist, are written, with the codes of the recording.</summary>
internal sealed record Spelling(IReadOnlyList<string> Titles, IReadOnlyList<string> Artists, IReadOnlyList<string> Codes)
{
    private const int MostSearches = 5;

    internal bool Title(string? title) => Titles.Any(name => Names.Same(name, title));
    internal bool Artist(string? artist) => Artists.Any(name => Names.Same(name, artist));

    /// <summary>For something found by its code: a name in another alphabet says nothing, but one that can be compared must be the same.</summary>
    internal bool Fits(string? title, string? artist) =>
        (Title(title) || Titles.All(name => Names.OtherAlphabet(name, title))) && (Artist(artist) || Artists.All(name => Names.OtherAlphabet(name, artist)));

    /// <summary>What to search for, with Latin letters first: services that write names differently mostly use those.</summary>
    internal IEnumerable<(string Title, string Artist)> Searches()
    {
        string[] titles = Few(Titles), artists = Few(Artists);
        return titles.SelectMany(title => artists.Select(artist => (title, artist))).Take(MostSearches);
    }

    private static string[] Few(IReadOnlyList<string> names) => [.. names.Where(Names.Latin).Take(2).Concat(names.Take(1)).Distinct()];

    /// <summary>Names from MusicBrainz, where people are sorted as "Chou, Jay".</summary>
    internal static IReadOnlyList<string> Written(string? name, string? sorted, IEnumerable<string?> others)
    {
        string? turned = sorted?.Split(", ") is [var last, var first] ? $"{first} {last}" : sorted;
        return [.. new[] { turned }.Concat(others.OrderByDescending(other => other != null && other.All(char.IsAscii))).Prepend(name).OfType<string>().Where(one => one.Length > 0).Distinct().Take(40)];
    }
}
