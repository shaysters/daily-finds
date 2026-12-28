namespace DailyFinds;

/// <summary>Picks that start from a country also get a genre each, as long as that is possible.</summary>
public class CountryGenreTests
{
    private static readonly GenreCatalogue Genres = new([new("r1", "rock", "Rock", [], 100, null), new("j1", "jazz", "Jazz", [], 100, null), new("f1", "folk", "Folk", [], 100, null)]);
    private static readonly CountryCatalogue Places = new([new("GH", "Ghana", "Africa", ["aka"], 670), new("IS", "Iceland", "Europe", ["isl"], 900), new("PE", "Peru", "Americas", ["spa"], 900), new("LV", "Latvia", "Europe", ["lav"], 900)]);

    private static async Task<(IReadOnlyList<Pick> Picks, int Asked)> Run(int seed, Func<CountryAsk, IReadOnlyList<Candidate>> found, Choices? choices = null)
    {
        int asked = 0;
        var music = new FakeMusic { Country = ask => { asked++; return found(ask); } };
        var result = await new Picker(music, Genres, new Random(seed), Places).Pick(new(new(2026, 12, 27), [PickKind.Song, PickKind.Artist, PickKind.Album],
            (choices ?? Choices.Default) with { NativeLanguage = true }, [], [], false), CancellationToken.None);
        return (result.Picks, asked);
    }

    [Fact]
    public async Task EachPickHasItsOwnGenre()
    {
        for (int seed = 0; seed < 30; seed++)
        {
            var (picks, _) = await Run(seed, ask => ask.Country.Code is "GH" or "PE" ? [FakeMusic.Item(tags: ["rock"]), FakeMusic.Item(tags: ["rock", "folk"])]
                : [FakeMusic.Item(tags: ["rock"]), FakeMusic.Item(tags: ["jazz"]), FakeMusic.Item(tags: ["folk"])]);
            Assert.Equal(3, picks.Count);
            Assert.Equal(3, picks.Select(pick => pick.GenreId).Distinct().Count());
        }
    }

    [Fact]
    public async Task AGenreIsSharedBeforeAPickIsLeftEmpty()
    {
        var (picks, asked) = await Run(1, _ => [FakeMusic.Item(tags: ["rock"]), FakeMusic.Item(tags: ["rock"])]);
        Assert.Equal(3, picks.Count);
        Assert.InRange(asked, 3, 7);
    }

    [Fact]
    public async Task OneChosenGenreCostsNoExtraSearches()
    {
        var (picks, asked) = await Run(1, _ => [FakeMusic.Item(tags: ["rock"])], Choices.Default with { AllGenres = false, GenreIds = ["r1"] });
        Assert.Equal(3, picks.Count);
        Assert.Equal(3, asked);
    }

    [Fact]
    public async Task ArtistsWithNoGenreMayComeTogether()
    {
        var (picks, asked) = await Run(1, _ => [FakeMusic.Item(tags: [])]);
        Assert.Equal(3, picks.Count);
        Assert.Equal(3, asked);
    }
}
