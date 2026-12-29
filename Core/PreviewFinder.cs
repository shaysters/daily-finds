using System.Text.Json.Nodes;

namespace DailyFinds;

public sealed record PreviewHit(Uri Audio, string Title, string Artist);

/// <summary>Finds a short preview. Audio addresses run out quickly, so ask each time one is played.</summary>
public sealed class PreviewFinder(Http http, ArtistGuide? guide = null)
{
    private readonly Deezer deezer = new(http);
    private readonly Itunes itunes = new(http);

    /// <returns>Null when no preview certainly belongs to this pick.</returns>
    /// <exception cref="SourceException">Nothing was found, and a service that might have it could not be reached.</exception>
    public async Task<PreviewHit?> Find(Pick pick, LyricsChoice lyrics, CancellationToken c)
    {
        if (pick.Free is { } free) return !Picker.LyricsFit(lyrics, pick.Explicitness) ? null : new(free.Audio, free.Song + ", the whole song", pick.ArtistName);
        SourceException? problem = null;
        try { if (await FromDeezer(pick, lyrics, c).ConfigureAwait(false) is { } hit) return hit; }
        catch (SourceException error) { problem = error; }
        try { if (await FromApple(pick, lyrics, c).ConfigureAwait(false) is { } hit) return hit; }
        catch (SourceException error) { problem ??= error; }
        // Last, because it takes longest: every other way the names are written.
        try { if (guide != null && await FromSpellings(pick, lyrics, c).ConfigureAwait(false) is { } hit) return hit; }
        catch (SourceException) { /* The shops themselves have answered, and that counts. */ }
        return problem == null ? null : throw problem;
    }

    private async Task<PreviewHit?> FromSpellings(Pick pick, LyricsChoice lyrics, CancellationToken c)
    {
        // Someone is waiting for this.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c);
        limit.CancelAfter(ArtistGuide.ExtraTime);
        try
        {
            if (await guide!.Spelled(pick, limit.Token).ConfigureAwait(false) is not { } names) return null;
            var song = pick.Kind == PickKind.Artist ? null : await deezer.Spelled(pick.Kind, names, limit.Token).ConfigureAwait(false);
            var hit = pick.Kind == PickKind.Album ? song.Rows("tracks", "data").Select(track => Deezer(track, pick.ArtistName, lyrics)).FirstOrDefault(one => one != null) : Deezer(song, pick.ArtistName, lyrics);
            if (hit != null || pick.Kind == PickKind.Album) return hit;
            // Without a country, Apple looks in its US shop.
            string? home = Country.Shop(pick.CountryCode) ?? Itunes.Home(string.Concat(names.Titles) + string.Concat(names.Artists));
            foreach (string? country in new[] { null, home == "US" ? null : home }.Distinct())
                if (Apple(await itunes.Spelled(PickKind.Song, names, country, limit.Token).ConfigureAwait(false), pick, lyrics) is { } found) return found;
            return null;
        }
        catch (OperationCanceledException error) when (!c.IsCancellationRequested) { throw new SourceException("The music services took too long.", error); }
    }

    private async Task<PreviewHit?> FromDeezer(Pick pick, LyricsChoice lyrics, CancellationToken c)
    {
        switch (pick.Kind)
        {
            case PickKind.Song:
                return Deezer(await Item(name => deezer.Song(pick.Title, name, pick.Isrc, c), artist => deezer.SongOf(artist, pick.Title, c)).ConfigureAwait(false), pick.ArtistName, lyrics);
            case PickKind.Album:
                var album = await Item(name => deezer.Album(pick.Title, name, c), artist => deezer.AlbumOf(artist, pick.Title, c)).ConfigureAwait(false);
                return album.Rows("tracks", "data").Select(track => Deezer(track, pick.ArtistName, lyrics)).FirstOrDefault(hit => hit != null);
            default:
                int? id = await (guide == null ? deezer.ArtistOf(pick, c) : guide.Find(pick, c)).ConfigureAwait(false);
                return id == null ? null : (await deezer.TopSongs(id.Value, c).ConfigureAwait(false)).Select(track => Deezer(track, pick.ArtistName, lyrics)).FirstOrDefault(hit => hit != null);
        }

        // By its number, then by the names on it, then through the artist's own page, whose name may be in another script.
        async Task<JsonNode?> Item(Func<string, Task<JsonNode?>> named, Func<int, Task<JsonNode?>> by)
        {
            if (await deezer.Listed(pick, c).ConfigureAwait(false) is { } listed) return listed;
            foreach (string name in new[] { pick.ArtistName, pick.MainArtist }.OfType<string>().Distinct())
                if (await named(name).ConfigureAwait(false) is { } found) return found;
            return guide != null && await guide.LinkedTo(pick, c).ConfigureAwait(false) is { } artist ? await by(artist).ConfigureAwait(false) : null;
        }
    }

    private async Task<PreviewHit?> FromApple(Pick pick, LyricsChoice lyrics, CancellationToken c)
    {
        string? title = pick.Kind switch { PickKind.Song => pick.Title, PickKind.Artist => pick.StartWith, _ => null };
        if (title == null) return null;
        var song = await itunes.Find(PickKind.Song, title, pick.ArtistName, c, pick.CountryCode).ConfigureAwait(false);
        return Apple(song, pick, lyrics);
    }

    private static PreviewHit? Apple(JsonNode? song, Pick pick, LyricsChoice lyrics) =>
        Hit(song.Str("previewUrl"), song.Str("trackName"), pick.ArtistName, Itunes.Label(PickKind.Song, song), lyrics);

    private static PreviewHit? Deezer(JsonNode? track, string artist, LyricsChoice lyrics) =>
        Hit(track.Str("preview"), track.Str("title"), artist, DailyFinds.Deezer.Label(track), lyrics);

    private static PreviewHit? Hit(string? audio, string? title, string artist, Explicitness label, LyricsChoice lyrics) =>
        title != null && Picker.LyricsFit(lyrics, label) && Uri.TryCreate(audio, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? new(address, title, artist) : null;
}
