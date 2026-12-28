namespace DailyFinds;

internal sealed class TempLibrary : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("DailyFindsTest-").FullName;
    internal Library Library { get; private set; }
    internal TempLibrary() => Library = new(folder);
    internal string Folder => folder;
    internal void Reload() => Library = new(folder);
    public void Dispose() => Directory.Delete(folder, true);

    internal static Pick Pick(PickKind kind = PickKind.Song, string id = "1", string title = "Title", string artist = "Artist") =>
        new(kind, id, title, artist, ["artist-" + id], 1991, "g1", "dream pop", "Dreamy.", "From dream pop.", null, Explicitness.No, new Dictionary<string, string>(), ["g1"]);
}
