using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>What to do with music that is free to use.</summary>
public enum FreeChoice { LeaveOut, MixIn, Only }

/// <summary>Where the whole song of a pick is on the Internet Archive, and under which licence.</summary>
/// <param name="Licence">For example by-nc/4.0, zero or mark.</param>
public sealed partial record FreeMusic(string Item, string File, string Song, string Licence)
{
    /// <summary>What the numbers of free music start with. No music database knows them.</summary>
    internal const string Start = "archive:";
    internal static string Number(string text) => Start + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..32];
    /// <summary>Artists of free music are only known by name.</summary>
    internal static string Artist(string name) => Number(Names.Artist(name));

    /// <summary>By their numbers, or by name when either one is only known by that.</summary>
    internal static bool SameArtist(IReadOnlyList<string> ids, string? name, Pick pick) => ids.Any(pick.ArtistIds.Contains)
        || name != null && pick.ArtistIds.Contains(Artist(name)) || ids.Any(id => id.StartsWith(Start, StringComparison.Ordinal)) && ids.Contains(Artist(pick.MainArtist ?? pick.ArtistName));

    public const string Site = "Internet Archive";

    /// <summary>Null when any part is not what the Archive would give, since a friend's message can hold anything.</summary>
    public FreeMusic? Checked() => ItemName().IsMatch(Item) && File.Length <= 300 && File.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) && !File.Contains('\\')
        && File.Split('/').All(part => part is not ("" or "." or "..")) && Song.Length > 0 && Allows(Licence) != "" ? this : null;

    internal static bool IsItem(string? name) => name != null && ItemName().IsMatch(name);
    public string Page => "https://archive.org/details/" + Item;
    public Uri Audio => new($"https://archive.org/download/{Item}/{string.Join('/', File.Split('/').Select(Uri.EscapeDataString))}");

    /// <summary>The short name of a licence that allows sharing, or null.</summary>
    public static string? LicenceOf(string? address)
    {
        var found = Address().Match(address ?? "");
        return !found.Success ? null : found.Groups["free"].Success ? found.Groups["free"].Value : found.Groups["licence"].Value;
    }

    /// <summary>What the licence allows, in plain words. Empty for one that is not known.</summary>
    public static string Allows(string licence)
    {
        if (licence == "zero") return Words.Of("Its page says the maker gave up their rights, so anyone may use it.");
        if (licence == "mark") return Words.Of("Its page says it is in the public domain, so anyone may use it.");
        if (!Licence_().IsMatch(licence)) return "";
        string kind = licence.Split('/')[0];
        return Words.Of("Its page gives the licence Creative Commons {licence}.", $"{kind.ToUpperInvariant()} {licence.Split('/')[1]}") + " " + kind switch
        {
            "by" => Words.Of("You may share and use it if you credit the artist."),
            "by-nc" => Words.Of("You may share and use it if you credit the artist and do not make money from it."),
            "by-nd" => Words.Of("You may share and use it if you credit the artist and do not change it or put it in a video."),
            "by-sa" => Words.Of("You may share and use it if you credit the artist and share your own version, or a video with it, under the same licence."),
            "by-nc-nd" => Words.Of("You may share and use it if you credit the artist, do not make money from it and do not change it or put it in a video."),
            _ => Words.Of("You may share and use it if you credit the artist, do not make money from it and share your own version, or a video with it, under the same licence.")
        };
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z")]
    private static partial Regex ItemName();
    [GeneratedRegex(@"^https?://(?:www\.)?creativecommons\.org/(?:licenses/(?<licence>by(?:-nc)?(?:-nd|-sa)?/\d\.\d)|publicdomain/(?<free>zero|mark)/)")]
    private static partial Regex Address();
    [GeneratedRegex(@"^by(?:-nc)?(?:-nd|-sa)?/\d\.\d\z")]
    private static partial Regex Licence_();
}

/// <param name="Genres">Music in any of these.</param>
/// <param name="Eras">Null for any time, also when it is not known.</param>
/// <param name="Start">Where in a long list to look, from 0 to 1.</param>
public sealed record FreeAsk(PickKind Kind, IReadOnlyList<string> Genres, IReadOnlyList<int>? Eras, double Start);
public sealed record FreeRelease(string Item, string Title, string Artist, int? Year, IReadOnlyList<string> Tags, string Licence);
public sealed record FreeTrack(string File, string Title, string Artist);
