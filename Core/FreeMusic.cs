using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>What to do with music that is free to use.</summary>
public enum FreeChoice { LeaveOut, MixIn, Only }

/// <summary>Where the whole song of a pick is on the Internet Archive, and under which licence.</summary>
/// <param name="Licence">For example by-nc/4.0, zero, mark or old.</param>
public sealed partial record FreeMusic(string Item, string File, string Song, string Licence)
{
    /// <summary>So old that its copyright in the US has run out.</summary>
    public const string Old = "old";
    public const string Site = "Internet Archive";

    /// <summary>Null when any part is not what the Archive would give, since a friend's message can hold anything.</summary>
    public FreeMusic? Checked() => ItemName().IsMatch(Item) && File.Length <= 300 && File.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) && !File.Contains('\\')
        && File.Split('/').All(part => part is not ("" or "." or "..")) && Song.Length > 0 && Words(Licence) != "" ? this : null;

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
    public static string Words(string licence)
    {
        if (licence == Old) return "It is over 100 years old and out of copyright in the US. Other countries have their own rules.";
        if (licence == "zero") return "Its maker gave up their rights, so anyone may use it.";
        if (licence == "mark") return "Its page says it is in the public domain, so anyone may use it.";
        if (!Licence_().IsMatch(licence)) return "";
        string[] parts = licence.Split('/')[0].Split('-');
        var limits = new List<string> { "credit the artist" };
        if (parts.Contains("nc")) limits.Add("do not make money from it");
        if (parts.Contains("nd")) limits.Add("do not change it");
        if (parts.Contains("sa")) limits.Add("share your own version under the same licence");
        string all = limits.Count == 1 ? limits[0] : string.Join(", ", limits.SkipLast(1)) + " and " + limits[^1];
        return $"Its licence, Creative Commons {parts.Aggregate("", (text, part) => text + (text == "" ? "" : "-") + part.ToUpperInvariant())} {licence.Split('/')[1]}, lets you share and use it if you {all}.";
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
/// <param name="Year">This year, which decides what is old enough.</param>
/// <param name="Start">Where in a long list to look, from 0 to 1.</param>
public sealed record FreeAsk(PickKind Kind, IReadOnlyList<string> Genres, IReadOnlyList<int>? Eras, int Year, double Start);
public sealed record FreeRelease(string Item, string Title, string Artist, int? Year, IReadOnlyList<string> Tags, string Licence);
public sealed record FreeTrack(string File, string Title, string Artist);
