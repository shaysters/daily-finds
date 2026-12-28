namespace DailyFinds;

public class RegionTests
{
    private static readonly Country Scotland = new("GB-SCT", "Scotland", "Europe", ["gla"], 1117, ["Scotland", "Glasgow"]);
    private static string Row(string id, string area, string begin, string country = "GB") => $$"""{"id":"{{id}}","name":"{{id}}","country":"{{country}}","area":{"name":"{{area}}"},"begin-area":{"name":"{{begin}}"} }""";

    [Fact]
    public async Task OnlyArtistsOfTheRegionCount()
    {
        var web = new FakeWeb().Text("ws/2/artist", $$"""{"count":4,"artists":[{{Row("a", "Scotland", "")}},{{Row("b", "United Kingdom", "Glasgow")}},{{Row("c", "Glasgow", "", "US")}},{{Row("d", "Leeds", "Leeds")}}]}""");
        var found = await new MusicBrainz(new Http(web, new FastClock())).ArtistsOf(new(Scotland, PickKind.Artist, [], null, false, Popularity.Balanced, 0), CancellationToken.None);
        Assert.Equal(["a", "b"], found.Select(artist => artist.Credit.Id));
        string asked = Uri.UnescapeDataString(web.Asked[0]);
        Assert.Contains("country:GB AND (", asked);
        Assert.Contains("beginarea:\"Glasgow\"", asked);
    }

    [Theory]
    [InlineData("GB-SCT", "country=GB")]
    [InlineData("SU", null)]
    [InlineData("GH", "country=GH")]
    public async Task AppleIsAskedInACountryItHas(string code, string? expected)
    {
        var web = new FakeWeb().Text("itunes", """{"results":[]}""");
        await new Itunes(new Http(web, new FastClock())).Find(PickKind.Song, "Title", "Artist", CancellationToken.None, code);
        Assert.Equal(expected == null ? 1 : 2, web.Asked.Count);
        if (expected != null) Assert.EndsWith(expected, web.Asked[1]);
    }

    [Fact]
    public async Task ACountryAndItsRegionsShareOneTurn()
    {
        var genres = new GenreCatalogue([new("r1", "rock", "Rock", [], 1000, null)]);
        var places = new CountryCatalogue([new("GB", "United Kingdom", "Europe", ["eng"], 1000), new("GB-SCT", "Scotland", "Europe", ["gla"], 1000, ["Scotland"]),
            new("GB-WLS", "Wales", "Europe", ["cym"], 1000, ["Wales"]), new("GH", "Ghana", "Africa", ["aka"], 1000)]);
        var music = new FakeMusic { Country = _ => [FakeMusic.Item()] };
        var codes = new List<string>();
        var choices = Choices.Default with { AllCountries = false, CountryCodes = ["GB", "GB-SCT", "GB-WLS", "GH"] };
        for (int seed = 0; seed < 400; seed++)
            codes.Add(Assert.Single((await new Picker(music, genres, new Random(seed), places).Pick(new(new(2026, 12, 27), [PickKind.Song], choices, [], [], false), CancellationToken.None)).Picks).CountryCode!);
        Assert.InRange(codes.Count(code => code == "GH"), 160, 240);
        foreach (string code in new[] { "GB", "GB-SCT", "GB-WLS" }) Assert.InRange(codes.Count(found => found == code), 40, 95);
    }
}
