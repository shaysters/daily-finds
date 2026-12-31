namespace DailyFinds;

public class CountryTests
{
    private static readonly GenreCatalogue Genres = new([new("r1", "rock", "Rock", [], 1000, null), new("h1", "highlife", "African", [], 100, null)]);
    private static readonly CountryCatalogue Places = new([
        new("GH", "Ghana", "Africa", ["aka", "ewe"], 670), new("US", "United States", "North America", ["eng"], 200000),
        new("IS", "Iceland", "Europe", ["isl"], 900), new("XX", "Quietland", "Europe", [], 5)]);
    private static readonly DateOnly Today = new(2026, 12, 27);

    private static Task<PickResult> Run(FakeMusic music, Choices choices, int seed = 1, PickKind[]? kinds = null, DayPicks[]? history = null, Block[]? blocks = null, bool surprise = false) =>
        new Picker(music, Genres, new Random(seed), Places).Pick(new(Today, kinds ?? [PickKind.Song], choices, blocks ?? [], history ?? [], surprise), CancellationToken.None);

    private static FakeMusic World(List<CountryAsk>? asked = null, params string[] tags) => new()
    {
        Genre = (_, _, _) => [FakeMusic.Item()], Country = ask => { asked?.Add(ask); return [FakeMusic.Item(tags: tags) with { Local = ask.LocalFirst == true }]; }
    };

    [Fact]
    public void TheListIsCompleteAndSensible()
    {
        var all = CountryCatalogue.Load();
        var (regions, whole) = (all.All.Where(country => country.Areas != null).ToArray(), all.All.Where(country => country is { Areas: null, IsLanguage: false }).ToArray());
        Assert.InRange(whole.Length, 240, 260);
        Assert.InRange(regions.Length, 60, 120);
        Assert.All(regions, region => Assert.True(region.Areas!.Count > 0 && region.Languages.Count > 0 && all.Find(Country.Whole(region.Code)) is { Areas: null }));
        foreach (string code in new[] { "GB-SCT", "ES-CT", "JP-47", "US-HI", "SU" }) Assert.NotNull(all.Find(code));
        Assert.All(all.All, country => Assert.True(country.Name.Length > 2 && country.Region.Length > 0 && country.Size > 0));
        foreach (var (code, language) in new[] { ("GB", "cym"), ("GH", "ewe"), ("JP", "jpn"), ("BR", "por"), ("IE", "gle"), ("IN", "tam"), ("PE", "que"), ("CN", "zho") })
            Assert.Contains(language, all.Find(code)!.Languages);
        Assert.DoesNotContain("eng", all.Find("GH")!.Languages);
        Assert.DoesNotContain("fra", all.Find("SN")!.Languages);
        Assert.True(all.All.Count(country => country.Languages.Count == 0) < 5);
    }

    [Fact]
    public async Task EveryCountryGetsATurnAndGenresStillDo()
    {
        var asked = new List<CountryAsk>();
        var picks = new List<Pick>();
        for (int seed = 0; seed < 400; seed++) picks.AddRange((await Run(World(asked), Choices.Default, seed)).Picks);
        Assert.InRange(picks.Count(pick => pick.CountryCode != null), 160, 240);
        foreach (string code in new[] { "GH", "US", "IS", "XX" }) Assert.InRange(picks.Count(pick => pick.CountryCode == code), 15, 110);
    }

    [Fact]
    public async Task OnlyChosenCountriesAreUsed()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var pick = Assert.Single((await Run(World(null, "highlife"), Choices.Default with { AllCountries = false, CountryCodes = ["GH"] }, seed)).Picks);
            Assert.Equal(("GH", "Ghana", "highlife"), (pick.CountryCode, pick.CountryName, pick.GenreName));
            Assert.Contains("Ghana", pick.Reason);
        }
    }

    [Fact]
    public async Task AChosenCountryWithNothingIsSaidNotReplaced()
    {
        var music = World();
        music.Country = _ => [];
        var result = await Run(music, Choices.Default with { AllCountries = false, CountryCodes = ["GH"] });
        Assert.Empty(result.Picks);
        Assert.Contains("countr", result.Problem);
    }

    [Fact]
    public async Task ACountryRestsForAWeek()
    {
        var before = Sample.Day("2026-12-24", Sample.Pick(PickKind.Song, "z") with { CountryCode = "GH" });
        var choices = Choices.Default with { AllCountries = false, CountryCodes = ["GH", "IS"] };
        for (int seed = 0; seed < 20; seed++) Assert.Equal("IS", Assert.Single((await Run(World(), choices, seed, history: [before])).Picks).CountryCode);
        Assert.Equal("GH", Assert.Single((await Run(World(), choices with { CountryCodes = ["GH"] }, history: [before])).Picks).CountryCode);
    }

    [Fact]
    public async Task LocalArtistsCountEvenWithNoGenreListed()
    {
        var asked = new List<CountryAsk>();
        var choices = Choices.Default with { AllCountries = false, CountryCodes = ["GH"] };
        int local = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            var pick = Assert.Single((await Run(World(asked), choices, seed)).Picks);
            Assert.Equal("", pick.GenreId);
            Assert.Contains("No genre is listed", pick.Reason);
            if (pick.Reason.Contains("few known listeners")) local++;
        }
        Assert.InRange(local, 30, 70);
        asked.Clear();
        await Run(World(asked), choices with { LocalArtists = false });
        Assert.All(asked, ask => Assert.Null(ask.LocalFirst));
    }

    [Fact]
    public async Task ChosenAndBlockedGenresStillCount()
    {
        var asked = new List<CountryAsk>();
        var ghana = Choices.Default with { AllCountries = false, CountryCodes = ["GH"] };
        var rockOnly = ghana with { AllGenres = false, GenreIds = ["r1"] };
        Assert.Empty((await Run(World(asked), rockOnly)).Picks);
        Assert.All(asked, ask => Assert.Equal(["rock"], ask.Genres));
        Assert.Empty((await Run(World(null, "highlife"), rockOnly)).Picks);
        Assert.Equal("r1", Assert.Single((await Run(World(null, "highlife", "rock"), rockOnly)).Picks).GenreId);
        Assert.Equal("h1", Assert.Single((await Run(World(null, "rock", "highlife"), rockOnly, surprise: true)).Picks).GenreId);
        Assert.Empty((await Run(World(null, "highlife"), ghana, blocks: [new(BlockTarget.Genre, "h1", "highlife")])).Picks);
    }

    [Fact]
    public async Task NativeLanguageAsksForItEveryTime()
    {
        var asked = new List<CountryAsk>();
        for (int seed = 0; seed < 40; seed++)
        {
            var pick = Assert.Single((await Run(World(asked), Choices.Default with { NativeLanguage = true }, seed)).Picks);
            Assert.NotEqual("XX", pick.CountryCode);
            Assert.Contains("own languages", pick.Reason);
        }
        Assert.All(asked, ask => Assert.True(ask.Native));
    }

    [Fact]
    public async Task TheReasonFitsAnArtist()
    {
        var pick = Assert.Single((await Run(World(), Choices.Default with { NativeLanguage = true }, kinds: [PickKind.Artist])).Picks);
        Assert.Contains("Found through a song titled in one of the country's own languages.", pick.Reason);
    }

    [Fact]
    public async Task WhenCountriesCannotBeReachedGenresStillWork()
    {
        var music = World();
        music.Country = _ => throw new SourceException("busy");
        for (int seed = 0; seed < 10; seed++) Assert.Single((await Run(music, Choices.Default, seed)).Picks);
        Assert.Contains("reach", (await Run(music, Choices.Default with { NativeLanguage = true })).Problem);
    }

    [Fact]
    public void RowsNameTheCountry()
    {
        Assert.Equal("Song: Title by Artist, 1991, dream pop, Ghana", ShareText.Row(Sample.Pick() with { CountryName = "Ghana" }));
        Assert.Equal("Artist: Name, Ghana", ShareText.Row(Sample.Pick(PickKind.Artist, title: "Name", artist: "Name", year: null, genreName: "") with { CountryName = "Ghana" }));
    }

    private const string Artists = """{"count":3,"artists":[{"id":"a1","name":"Local One","country":"GH","tags":[{"name":"highlife","count":2}]},{"id":"a2","name":"Star","country":"GH"},{"id":"a3","name":"Local Two","country":"GH","type":"Group","life-span":{"begin":"1975"}}]}""";
    private const string Listeners = """[{"artist_mbid":"a1","total_user_count":7},{"artist_mbid":"a2","total_user_count":5000},{"artist_mbid":"a3","total_user_count":null}]""";
    private static string Release(string id, string artist, string language, string secondary = "") =>
        $$$"""{"id":"{{{id}}}","title":"T{{{id}}}","date":"1978-01-01","text-representation":{"language":"{{{language}}}"},"release-group":{"id":"g{{{id}}}","title":"G{{{id}}}","primary-type":"Album","secondary-types":[{{{secondary}}}]},"artist-credit":[{"name":"N{{{artist}}}","artist":{"id":"{{{artist}}}","name":"N{{{artist}}}"}}]}""";

    private static FakeWeb Web() => new FakeWeb().Text("/ws/2/artist", Artists).Text("popularity/artist", Listeners)
        .Text("/ws/2/release", $$"""{"count":5,"releases":[{{Release("1", "a1", "aka")}},{{Release("2", "a3", "eng")}},{{Release("3", "a3", "aka", "\"Live\"")}},{{Release("4", "a2", "aka")}},{{Release("5", "stranger", "aka")}}]}""");

    private static async Task<IReadOnlyList<Candidate>> Ask(FakeWeb web, bool? local, bool native, PickKind kind = PickKind.Album, params string[] genres) =>
        await new MusicService(new Http(web, new FastClock())).ByCountry(new(Places.Find("GH")!, kind, genres, local, native, Popularity.Balanced, 0.5), CancellationToken.None);

    [Fact]
    public async Task LocalMeansFewListeners()
    {
        var web = Web();
        // A real search returns only the artists asked for, so the stand-in's extra rows must be ignored.
        // Who comes first among the local ones changes each time.
        Assert.Equal([("a1", true), ("a3", true), ("a2", false)], (await Ask(web, true, false)).Select(item => (item.Artists[0].Id, item.Local)).OrderBy(item => !item.Local).ThenBy(item => item.Id));
        Assert.Equal([true, true, false], (await Ask(Web(), true, false)).Select(item => item.Local));
        Assert.Equal([false, true, true], (await Ask(Web(), false, false)).Select(item => item.Local));
        Assert.Equal(["a2"], (await Ask(Web(), null, false)).Select(item => item.Artists[0].Id));
    }

    [Fact]
    public async Task NativeKeepsOnlyTheCountrysLanguages()
    {
        var web = Web();
        var item = (await Ask(web, true, true))[0];
        Assert.DoesNotContain("a3", (await Ask(Web(), true, true)).Select(row => row.Artists[0].Id));
        Assert.Equal(("a1", "g1", 1978), (item.Artists[0].Id, item.AlbumId, item.SongYear));
        Assert.Equal(["highlife"], item.Tags);
        Assert.Contains(web.Asked, address => address.Contains(Uri.EscapeDataString("lang:(aka OR ewe)")));
    }

    [Fact]
    public async Task SongsComeFromThoseReleases()
    {
        var web = Web().Text("/ws/2/recording", """{"count":1,"recordings":[{"id":"s1","title":"Song","first-release-date":"1977","isrcs":["X1"],"artist-credit":[{"name":"Local One","joinphrase":" & ","artist":{"id":"a1","name":"Local One"}},{"name":"Guest","artist":{"id":"b","name":"Guest"}}],"releases":[{"id":"1","title":"T1","release-group":{"id":"g1","title":"G1"}}]}]}""");
        var item = Assert.Single(await Ask(web, true, true, PickKind.Song));
        Assert.Equal(("s1", "Song", "Local One & Guest", 1977, "X1", "G1"), (item.RecordingId, item.Song, item.ArtistName, item.SongYear, item.Isrc, item.Album));
        Assert.Equal(["a1", "b"], item.Artists.Select(artist => artist.Id));
    }

    [Theory]
    [InlineData(231458, 0.0, "arid%3A000%2A")]
    [InlineData(231458, 0.99999, "arid%3Afff%2A")]
    [InlineData(2205, 0.5, "arid%3A8%2A")]
    [InlineData(300, 0.5, "offset=100")]
    public async Task EveryArtistCanBeReached(int size, double start, string expected)
    {
        // The service refuses anything past its first 500 results.
        foreach (bool local in new[] { true, false })
        {
            var web = Web();
            await new MusicService(new Http(web, new FastClock())).ByCountry(new(Places.Find("GH")! with { Size = size }, PickKind.Album, [], local, false, Popularity.Balanced, start), CancellationToken.None);
            string first = web.Asked[0];
            if (local) Assert.Contains(expected, first);
            else Assert.DoesNotContain("arid", first);
            var offset = System.Text.RegularExpressions.Regex.Match(first, @"offset=(\d+)");
            Assert.True(!offset.Success || int.Parse(offset.Groups[1].Value) <= 400, first);
        }
    }

    [Fact]
    public async Task GenresNarrowTheSearch()
    {
        var web = Web();
        await Ask(web, true, false, PickKind.Album, "rock", "highlife");
        Assert.Contains(web.Asked, address => address.Contains(Uri.EscapeDataString("tag:(\"rock\" OR \"highlife\")")));
    }
}
