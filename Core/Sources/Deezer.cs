using System.Text.Json.Nodes;

namespace DailyFinds;

internal sealed class Deezer(Http http)
{
    private const string Root = "https://api.deezer.com/";

    internal async Task<JsonNode?> Song(string title, string artist, string? isrc, CancellationToken c, bool certain = false)
    {
        if (isrc != null && await http.Json(Root + "track/isrc:" + Uri.EscapeDataString(isrc), c).ConfigureAwait(false) is { } exact
            && Fits(exact.Str("title"), title) && Fits(exact.Str("artist", "name"), artist)) return exact;
        // Something named after its artist could be by anyone of that name.
        if (certain && Names.Same(title, artist)) return null;
        var found = await Search("search", artist + " " + title, c).ConfigureAwait(false);
        return found.FirstOrDefault(track => Names.Same(track.Str("title"), title) && Names.Same(track.Str("artist", "name"), artist));
    }

    // The code is of this very recording, so a name in another alphabet is no reason to doubt it.
    private static bool Fits(string? there, string here) => Names.Same(there, here) || Names.OtherAlphabet(there, here);

    /// <summary>A song or album by any of the names it and its artist go by.</summary>
    internal async Task<JsonNode?> Spelled(PickKind kind, Spelling names, CancellationToken c)
    {
        bool album = kind == PickKind.Album;
        foreach (string code in album ? [] : names.Codes.Take(4))
            if (await http.Json(Root + "track/isrc:" + Uri.EscapeDataString(code), c).ConfigureAwait(false) is { } track && names.Fits(track.Str("title"), track.Str("artist", "name"))) return track;
        foreach (var (title, artist) in names.Searches())
        {
            var found = (await Search(album ? "search/album" : "search", artist + " " + title, c).ConfigureAwait(false))
                .FirstOrDefault(row => names.Title(row.Str("title")) && names.Artist(row.Str("artist", "name")));
            if (found != null) return album ? await http.Json(Root + "album/" + found.Int("id"), c).ConfigureAwait(false) : found;
        }
        return null;
    }

    internal async Task<JsonNode?> Album(string title, string artist, CancellationToken c)
    {
        var found = await Search("search/album", artist + " " + title, c).ConfigureAwait(false);
        return found.FirstOrDefault(album => Names.Same(album.Str("title"), title) && Names.Same(album.Str("artist", "name"), artist)).Int("id") is { } id
            ? await http.Json(Root + "album/" + id, c).ConfigureAwait(false) : null;
    }

    /// <summary>A song or album that was listed by its Deezer number, as long as the title still fits.</summary>
    internal async Task<JsonNode?> Listed(Pick pick, CancellationToken c)
    {
        string what = pick.Kind == PickKind.Song ? "track" : "album", start = pick.Kind == PickKind.Song ? "deezer-song-" : "deezer-album-";
        if (pick.Kind == PickKind.Artist || !pick.Id.StartsWith(start, StringComparison.Ordinal) || !long.TryParse(pick.Id.AsSpan(start.Length), System.Globalization.NumberStyles.None, null, out long id)) return null;
        var found = await http.Json($"{Root}{what}/{id}", c).ConfigureAwait(false);
        return Names.Same(found.Str("title"), pick.Title) ? found : null;
    }

    /// <summary>The artist a Deezer address is about, if it is about one.</summary>
    internal static int? ArtistOn(string? page) => Platforms.Of(page) == "Deezer" && new Uri(page!).Segments is [.., "artist/", var last] && int.TryParse(last.Trim('/'), out int id) ? id : null;

    /// <summary>Many artists share a name, so without a link this goes through music that is certainly theirs.</summary>
    internal async Task<int?> ArtistOf(Pick pick, CancellationToken c)
    {
        if (pick.Kind == PickKind.Artist && ArtistOn(pick.Links.GetValueOrDefault("Deezer")) is { } known) return known;
        string? song = pick.Kind switch { PickKind.Song => pick.Title, PickKind.Artist => pick.StartWith, _ => null };
        foreach (string name in new[] { pick.ArtistName, pick.MainArtist }.OfType<string>().Distinct())
        {
            var found = pick.Kind == PickKind.Album ? Names.Same(pick.Title, name) ? null : await Album(pick.Title, name, c).ConfigureAwait(false)
                : song == null ? null : await Song(song, name, pick.Kind == PickKind.Song ? pick.Isrc : null, c, certain: true).ConfigureAwait(false);
            if (found.Int("artist", "id") is { } id) return id;
        }
        return null;
    }

    /// <summary>A song by an artist who is certain, whatever their name is here.</summary>
    internal async Task<JsonNode?> SongOf(int artist, string title, CancellationToken c) =>
        (await Search("search", title, c).ConfigureAwait(false)).Concat(await TopSongs(artist, c).ConfigureAwait(false)).FirstOrDefault(track => track.Int("artist", "id") == artist && Names.Same(track.Str("title"), title));

    internal async Task<JsonNode?> AlbumOf(int artist, string title, CancellationToken c) =>
        (await AlbumsOf(artist, c).ConfigureAwait(false)).FirstOrDefault(album => Names.Same(album.Str("title"), title)).Int("id") is { } id ? await http.Json(Root + "album/" + id, c).ConfigureAwait(false) : null;

    internal async Task<JsonNode[]> AlbumsOf(long artist, CancellationToken c) =>
        [.. (await http.Json($"{Root}artist/{artist}/albums?limit=100", c).ConfigureAwait(false)).Rows("data")];

    internal async Task<JsonNode[]> TopSongs(long artist, CancellationToken c) =>
        [.. (await http.Json($"{Root}artist/{artist}/top?limit=25", c).ConfigureAwait(false)).Rows("data")];

    private async Task<IEnumerable<JsonNode>> Search(string kind, string words, CancellationToken c) =>
        (await http.Json($"{Root}{kind}?q={Uri.EscapeDataString(words)}&limit=25", c).ConfigureAwait(false)).Rows("data");

    internal static Explicitness Label(JsonNode? item) => item.Int("explicit_content_lyrics") switch { 0 => Explicitness.No, 1 => Explicitness.Yes, _ => Explicitness.Unknown };
}
