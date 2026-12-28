namespace DailyFinds;

internal sealed class TempFolder : IDisposable
{
    internal string Path { get; } = Directory.CreateTempSubdirectory("DailyFindsTest-").FullName;
    internal string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, true);
}

internal static class Sample
{
    internal static Pick Pick(PickKind kind = PickKind.Song, string id = "1", string title = "Title", string artist = "Artist",
        string[]? artistIds = null, int? year = 1991, string genre = "g1", string genreName = "dream pop", string[]? tags = null,
        Dictionary<string, string>? links = null, string? isrc = null) =>
        new(kind, id, title, artist, artistIds ?? ["artist-" + id], year, genre, genreName, null, "From dream pop.", isrc,
            Explicitness.Unknown, links ?? [], tags ?? [genre]);

    internal static DayPicks Day(string date, params Pick[] picks) =>
        new(DateOnly.Parse(date), false, [PickKind.Song, PickKind.Artist, PickKind.Album], picks, null, false);
}
