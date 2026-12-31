namespace DailyFinds;

/// <summary>Languages that no country in the list has, or that would drown in a big one, have a place of their own.</summary>
public class LanguageEntryTests
{
    private static readonly Country Navajo = new("L-nav", "Navajo", "Languages", ["nav"], 30), Latin = new("L-lat", "Latin", "Languages", ["lat"], 4000), Ghana = new("GH", "Ghana", "Africa", ["aka"], 670);
    private static readonly GenreCatalogue Genres = new([new("r1", "rock", "Rock", [], 1000, null)]);

    private static string Release(string id, string artist, string language) => $$$"""{"id":"r{{{id}}}","title":"T{{{id}}}","date":"1999","release-group":{"id":"g{{{id}}}","title":"T{{{id}}}"},"text-representation":{"language":"{{{language}}}"},"artist-credit":[{"name":"{{{artist}}}","artist":{"id":"{{{artist}}}","name":"{{{artist}}}"}}]}""";

    private static async Task<Pick> One(FakeMusic music, int seed, Choices choices, params DayPicks[] history) =>
        Assert.Single((await new Picker(music, Genres, new Random(seed), new([Navajo, Latin, Ghana])).Pick(new(new(2026, 12, 31), [PickKind.Song], choices, [], history, false), CancellationToken.None)).Picks);

    private static Choices Only(params string[] codes) => Choices.Default with { AllCountries = false, CountryCodes = [.. codes] };

    [Fact]
    public void TheListHasThem()
    {
        var all = CountryCatalogue.Load();
        var languages = all.All.Where(country => country.IsLanguage).ToArray();
        Assert.InRange(languages.Length, 10, 60);
        Assert.All(languages, language => Assert.True(language is { Region: "Languages", Areas: null, Languages.Count: > 0, Size: > 0 } && language.Code == "L-" + language.Languages[0]));
        foreach (string name in new[] { "Latin", "Esperanto", "Romani", "Old Norse" }) Assert.Contains(languages, language => language.Name == name);
        // Languages with only a handful of releases go with the country they are spoken in instead.
        foreach (var (code, language) in new[] { ("US", "nav"), ("CA", "cre"), ("SE", "sma"), ("RU", "chv"), ("GB", "cym") }) Assert.Contains(language, all.Find(code)!.Languages);
        Assert.Contains("Languages", all.Regions);
        Assert.DoesNotContain(all.All, country => !country.IsLanguage && country.Region == "Languages");
    }

    [Fact]
    public async Task TheMusicIsFoundByItsLanguageAndNotByACountry()
    {
        var web = new FakeWeb().Text("ws/2/release?", $$"""{"count":3,"releases":[{{Release("1", "a", "nav")}},{{Release("2", "b", "eng")}},{{Release("3", "c", "nav")}}]}""")
            .Text("ws/2/artist?", """{"count":2,"artists":[{"id":"a","name":"A","country":"US","tags":[{"name":"rock","count":1}]},{"id":"c","name":"C","type":"Group","life-span":{"begin":"1970"}}]}""");
        var source = new MusicBrainz(new Http(web, new FastClock()));
        var ask = new CountryAsk(Navajo, PickKind.Album, [], null, false, Popularity.Balanced, 0);
        var (artists, releases) = await source.InLanguage(ask, CancellationToken.None);
        Assert.Equal(["a", "c"], artists.Select(artist => artist.Credit.Id).Order());
        Assert.Equal(["a", "c"], releases.Keys.Order());
        Assert.Equal(["rock"], artists.Single(artist => artist.Credit.Id == "a").Tags);
        Assert.Contains("lang:(nav)", Uri.UnescapeDataString(web.Asked[0]));
        Assert.DoesNotContain(web.Asked, address => address.Contains("country"));
    }

    [Fact]
    public async Task KnownMistakesInTheDatabaseAreLeftOut()
    {
        var web = new FakeWeb().Text("ws/2/release?", $$"""{"count":2,"releases":[{{Release("1", "Pearl Jam", "liv")}},{{Release("2", "Stalt aim", "liv")}}]}""")
            .Text("ws/2/artist?", """{"count":2,"artists":[{"id":"Pearl Jam","name":"Pearl Jam"},{"id":"Stalt aim","name":"Stalt aim"}]}""");
        var (artists, _) = await new MusicBrainz(new Http(web, new FastClock())).InLanguage(new(new("L-liv", "Livonian", "Languages", ["liv"], 5), PickKind.Album, [], null, false, Popularity.Balanced, 0), CancellationToken.None);
        Assert.Equal("Stalt aim", Assert.Single(artists).Credit.Name);
        // Everything filed as Dakota was Dutch, Danish or Czech, and much of Ancient Greek was not.
        Assert.DoesNotContain(CountryCatalogue.Load().All, country => country.Languages.Contains("dak") || country.Code == "L-grc");
    }

    [Fact]
    public async Task ChosenGenresCountHereToo()
    {
        var web = new FakeWeb().Text("ws/2/release?", $$"""{"count":1,"releases":[{{Release("1", "a", "nav")}}]}""").Text("ws/2/artist?", """{"count":0,"artists":[]}""");
        var (artists, releases) = await new MusicBrainz(new Http(web, new FastClock())).InLanguage(new(Navajo, PickKind.Song, ["rock"], null, false, Popularity.Balanced, 0), CancellationToken.None);
        Assert.Empty(artists);
        Assert.Empty(releases);
        Assert.Contains("tag:(\"rock\")", Uri.UnescapeDataString(web.Asked[1]));
    }

    [Fact]
    public async Task ItSaysWhichLanguageAndNeverCallsItACountry()
    {
        var music = new FakeMusic { Country = _ => [FakeMusic.Item() with { Local = true }] };
        var pick = await One(music, 1, Only("L-nav") with { NativeLanguage = true });
        Assert.Equal("L-nav", pick.CountryCode);
        Assert.Equal("Titled in Navajo.", pick.Reason.Replace(" No genre is listed.", ""));
        var artist = Assert.Single((await new Picker(music, Genres, new Random(1), new([Navajo])).Pick(new(new(2026, 12, 31), [PickKind.Artist], Only("L-nav"), [], [], false), CancellationToken.None)).Picks);
        Assert.StartsWith("Found through a song titled in Navajo.", artist.Reason);
        // A row or a message to a friend would otherwise make it sound like a genre or a place.
        Assert.EndsWith(", in Navajo", ShareText.Row(pick));
        Assert.Contains("in Navajo)", ShareText.Line(pick));
        Assert.Null(Country.Shop("L-nav"));
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.AddDay(Sample.Day("2026-12-30", pick));
        string text = Journey.Text(library, Genres, new(2026, 12, 31));
        Assert.Contains("Countries: 0", text);
        Assert.DoesNotContain("Newest countries", text);
        Assert.Contains("Music found by its language:\r\nNavajo: 1", text);
    }

    [Fact]
    public async Task AllLanguagesTogetherShareOneTurn()
    {
        var music = new FakeMusic { Country = _ => [FakeMusic.Item()] };
        var codes = new List<string>();
        for (int seed = 0; seed < 300; seed++) codes.Add((await One(music, seed, Only("L-nav", "L-lat", "GH"))).CountryCode!);
        Assert.InRange(codes.Count(code => code == "GH"), 100, 200);
        Assert.All(new[] { "L-nav", "L-lat" }, code => Assert.Contains(code, codes));
        // Someone who only wants two languages gets them in turn.
        var before = Sample.Day("2026-12-30", Sample.Pick(PickKind.Song, "z") with { CountryCode = "L-lat" });
        for (int seed = 0; seed < 20; seed++) Assert.Equal("L-nav", (await One(music, seed, Only("L-nav", "L-lat"), before)).CountryCode);
    }
}
