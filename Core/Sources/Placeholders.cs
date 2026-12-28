namespace DailyFinds;

/// <summary>Entries MusicBrainz uses where there is no artist to name. Listed there as "special purpose artist".</summary>
internal static class Placeholders
{
    private const string VariousArtists = "89ad4ac3-39f7-470e-963a-56509c546377";
    private static readonly HashSet<string> All =
    [
        "eec63d3c-3b81-4ad4-b1e4-7c147d4d2b61", // [no artist]
        "80a8851f-444c-4539-892b-ad2a49292aa9", // [language instruction]
        "314e1c25-dde7-4e4d-b2f4-0a7b9f7c56dc", // [dialogue]
        "f731ccc4-e22a-43af-a747-64213329e088", // [anonymous]
        "125ec42a-7229-4250-afc5-e057484327fe", // [unknown]
        "9be7f096-97ec-4615-8957-8d40b5dcbc41", // [traditional]
        "33cf029c-63b0-41a0-9855-be2a3665fb3b", // [data]
        "66ea0139-149f-4a0c-8fbf-5ea9ec4a6e49", // [Disney]
        "90068d37-bae7-4292-be4a-704c145bd616", // [church chimes]
        "7e84f845-ac16-41fe-9ff8-df12eb32af55", // MusicBrainz Test Artist
        "a0ef7e1d-44ff-4039-9435-7d5fefdeecc9", // [theatre]
        "459a4aa6-b6b7-4c89-a42b-03acddbe1f80"  // [unknown animal]
    ];

    /// <summary>True when the music has no real main artist. An unknown guest does no harm.</summary>
    internal static bool Lead(IEnumerable<string?> artistIds)
    {
        string?[] ids = [.. artistIds];
        return ids.Length == 0 || ids[0] is { } first && All.Contains(first) || ids.Contains(VariousArtists);
    }
}
