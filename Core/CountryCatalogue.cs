using System.Text.Json;

namespace DailyFinds;

/// <param name="Languages">The country's own languages, as three-letter codes. Languages brought from elsewhere are left out where others exist.</param>
/// <param name="Areas">For a region: the names of the region and its towns, as MusicBrainz has them.</param>
/// <param name="Size">How many artists were listed for it when the list was made.</param>
public sealed record Country(string Code, string Name, string Region, IReadOnlyList<string> Languages, int Size, IReadOnlyList<string>? Areas = null)
{
    private static readonly string[] Former = ["SU", "YU", "XC", "XG", "CS", "AN"];

    /// <summary>A language with a place of its own, such as L-nav for Navajo. Its music is found by the language, from any country.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsLanguage => Language(Code);
    internal static bool Language(string? code) => code?.StartsWith("L-", StringComparison.Ordinal) == true;

    /// <summary>The country itself, for a region such as GB-SCT. All languages count as one, so together they get one turn.</summary>
    public static string Whole(string code) => code.Split('-')[0];

    /// <summary>The country to ask a shop for, if there still is one.</summary>
    internal static string? Shop(string? code) => code == null || Language(code) || Former.Contains(code) ? null : Whole(code);
}

public sealed class CountryCatalogue
{
    private readonly Dictionary<string, Country> byCode;

    public CountryCatalogue(IEnumerable<Country> countries)
    {
        All = [.. countries];
        byCode = All.ToDictionary(country => country.Code);
        Regions = [.. All.Select(country => country.Region).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
    }

    public static CountryCatalogue Load()
    {
        using var file = typeof(CountryCatalogue).Assembly.GetManifestResourceStream("DailyFinds.Countries.json")!;
        return new(JsonSerializer.Deserialize<Country[]>(file, JsonSerializerOptions.Web)!);
    }

    public IReadOnlyList<Country> All { get; }
    public IReadOnlyList<string> Regions { get; }
    public Country? Find(string code) => byCode.GetValueOrDefault(code);
}
