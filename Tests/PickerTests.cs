namespace DailyFinds;

public class PickerTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);
    private static readonly GenreCatalogue Genres = new([
        new("r1", "rock", "Rock", [], 1000, "Rock music"), new("r2", "indie", "Rock", ["r1"], 10, null), new("r3", "grunge", "Rock", ["r1"], 10, null),
        new("j1", "jazz", "Jazz", [], 1000, null), new("s1", "samba", "Brazilian", [], 1000, null), new("e1", "obscure", "Rock", [], 0, null)]);

    private static PickRequest Ask(Choices? choices = null, PickKind[]? kinds = null, Block[]? blocks = null, DayPicks[]? history = null, bool surprise = false) =>
        new(Today, kinds ?? [PickKind.Song, PickKind.Artist, PickKind.Album], choices ?? Choices.Default, blocks ?? [], history ?? [], surprise);

    private static Task<PickResult> Run(FakeMusic music, PickRequest ask, int seed = 1) => new Picker(music, Genres, new Random(seed)).Pick(ask, CancellationToken.None);

    private static Dictionary<string, double> Share(PickRequest ask)
    {
        var picker = new Picker(new FakeMusic(), Genres, new Random(5));
        return Enumerable.Range(0, 20000).Select(_ => picker.Draw(ask, [])!.Id).GroupBy(id => id).ToDictionary(group => group.Key, group => group.Count() / 20000d);
    }

    [Fact]
    public void FamiliesComeUpEvenly()
    {
        var share = Share(Ask());
        foreach (double family in new[] { share["j1"], share["s1"], share["r1"] + share["r2"] + share["r3"] + share.GetValueOrDefault("e1") }) Assert.InRange(family, 0.30, 0.367);
        Assert.InRange(share["r1"] / share["r2"], 1.7, 2.3);
        Assert.True(share.GetValueOrDefault("e1") < share["r2"] / 5);
    }

    [Fact]
    public async Task ADayGivesThreeDifferentGenresAndArtists()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var result = await Run(FakeMusic.Endless(), Ask(), seed);
            Assert.Null(result.Problem);
            Assert.Equal([PickKind.Song, PickKind.Artist, PickKind.Album], result.Picks.Select(pick => pick.Kind));
            Assert.Equal(3, result.Picks.Select(pick => pick.GenreId).Distinct().Count());
            Assert.Equal(3, result.Picks.SelectMany(pick => pick.ArtistIds).Distinct().Count());
        }
    }

    [Fact]
    public async Task OnlyChosenKindsAndGenresAreUsed()
    {
        var choices = Choices.Default with { AllGenres = false, GenreIds = ["s1"] };
        var result = await Run(FakeMusic.Endless(), Ask(choices, [PickKind.Artist]));
        var pick = Assert.Single(result.Picks);
        Assert.Equal(("s1", PickKind.Artist), (pick.GenreId, pick.Kind));
        Assert.Equal(pick.ArtistName, pick.Title);
        Assert.StartsWith("Song", pick.StartWith);
        Assert.Contains("samba", pick.Reason);
    }

    [Fact]
    public async Task NothingRepeats()
    {
        var old = Sample.Day("2024-01-01", Sample.Pick(PickKind.Song, "old", "Song old", "Artist old"));
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("old"), FakeMusic.Item("copy", song: "SONG OLD", artists: [new("q", "Artist Old", null)]), FakeMusic.Item("new")] };
        for (int seed = 0; seed < 10; seed++)
            Assert.Equal("new", Assert.Single((await Run(music, Ask(kinds: [PickKind.Song], history: [old]), seed)).Picks).Id);
    }

    [Theory]
    [InlineData("2026-10-01", false)]
    [InlineData("2026-09-27", true)]
    public async Task AnArtistWaitsNinetyDays(string date, bool allowed)
    {
        var before = Sample.Day(date, Sample.Pick(PickKind.Album, "z", artistIds: ["guest", "artist-1"]));
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("1")] };
        Assert.Equal(allowed, (await Run(music, Ask(kinds: [PickKind.Song], history: [before]))).Picks.Count == 1);
    }

    [Fact]
    public async Task ErasAreKept()
    {
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("a", 1985), FakeMusic.Item("b", null), FakeMusic.Item("c", 1971)] };
        var result = await Run(music, Ask(Choices.Default with { Eras = [1970] }, [PickKind.Song]));
        Assert.Equal("c", Assert.Single(result.Picks).Id);
        var none = await Run(music, Ask(Choices.Default with { Eras = [2000] }, [PickKind.Song]));
        Assert.Empty(none.Picks);
        Assert.Contains("eras", none.Problem);
    }

    [Fact]
    public async Task AnUnknownYearIsFineWhenEveryEraIsChosen()
    {
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("b", null)] };
        Assert.Single((await Run(music, Ask(kinds: [PickKind.Song]))).Picks);
    }

    [Fact]
    public async Task AGroupUsesTheYearItBegan()
    {
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("a", 1999, artists: [new("g", "Group", 1971)])] };
        var pick = Assert.Single((await Run(music, Ask(Choices.Default with { Eras = [1970] }, [PickKind.Artist]))).Picks);
        Assert.Equal(1971, pick.Year);
        Assert.Empty((await Run(music, Ask(Choices.Default with { Eras = [1990] }, [PickKind.Artist]))).Picks);
    }

    [Fact]
    public async Task RejectedAlbumsAreNeverUsed()
    {
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("live"), FakeMusic.Item("good")] };
        var good = music.Album;
        music.Album = id => id == "live" ? new(AlbumCheck.Rejected) : good(id);
        for (int seed = 0; seed < 10; seed++) Assert.Equal("good", Assert.Single((await Run(music, Ask(kinds: [PickKind.Album]), seed)).Picks).Id);
    }

    [Fact]
    public async Task AnUncheckedAlbumLeavesTheRowEmpty()
    {
        var music = FakeMusic.Endless();
        music.Album = _ => new(AlbumCheck.Unknown);
        var result = await Run(music, Ask());
        Assert.Equal([PickKind.Song, PickKind.Artist], result.Picks.Select(pick => pick.Kind));
        Assert.Contains("busy", result.Problem);
    }

    [Fact]
    public async Task SurprisesComeFromOutsideTheChoicesButNeverFromBlocks()
    {
        var choices = Choices.Default with { AllGenres = false, GenreIds = ["r1", "r2", "r3", "e1"] };
        for (int seed = 0; seed < 20; seed++)
        {
            var result = await Run(FakeMusic.Endless(), Ask(choices, [PickKind.Song], [new(BlockTarget.Genre, "j1", "jazz")], surprise: true), seed);
            Assert.Equal("s1", Assert.Single(result.Picks).GenreId);
            Assert.Contains("surprise", result.Picks[0].Reason, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task BlockedMusicIsPassedOver()
    {
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("1", tags: ["jazz"]), FakeMusic.Item("2")] };
        for (int seed = 0; seed < 10; seed++)
            Assert.Equal("2", Assert.Single((await Run(music, Ask(kinds: [PickKind.Song], blocks: [new(BlockTarget.Genre, "j1", "jazz", false, true)]), seed)).Picks).Id);
    }

    [Fact]
    public async Task PopularityWidensBeforeTheGenreChanges()
    {
        var asked = new List<(string, int, int)>();
        var music = new FakeMusic { Genre = (genre, from, to) => { asked.Add((genre, from, to)); return []; } };
        var result = await Run(music, Ask(Choices.Default with { Popularity = Popularity.HiddenGems }, [PickKind.Song]));
        Assert.Equal((0, 20), (asked[0].Item2, asked[0].Item3));
        Assert.Equal((asked[0].Item1, 0, 100), asked[1]);
        Assert.NotEqual(asked[0].Item1, asked[2].Item1);
        Assert.True(asked.Select(ask => ask.Item1).Distinct().Count() <= 12);
        Assert.Contains("genres", result.Problem);
    }

    [Fact]
    public async Task WellKnownStartsAtTheTop()
    {
        (int, int) first = default;
        var music = new FakeMusic { Genre = (_, from, to) => { if (first == default) first = (from, to); return [FakeMusic.Item()]; } };
        await Run(music, Ask(Choices.Default with { Popularity = Popularity.WellKnown }, [PickKind.Song]));
        Assert.Equal((80, 100), first);
    }

    [Theory]
    [InlineData(LyricsChoice.NonExplicitOnly, "clean")]
    [InlineData(LyricsChoice.ExplicitOnly, "rude")]
    public async Task LyricsChoiceLeavesOutTheOppositeAndTheUnlabelled(LyricsChoice lyrics, string expected)
    {
        var music = new FakeMusic
        {
            Genre = (_, _, _) => [FakeMusic.Item("rude"), FakeMusic.Item("unsure"), FakeMusic.Item("clean")],
            Label = (_, title) => title.EndsWith("rude") ? Explicitness.Yes : title.EndsWith("clean") ? Explicitness.No : Explicitness.Unknown
        };
        foreach (var kind in Enum.GetValues<PickKind>())
            for (int seed = 0; seed < 6; seed++)
                Assert.EndsWith(expected, Assert.Single((await Run(music, Ask(Choices.Default with { Lyrics = lyrics }, [kind]), seed)).Picks).ArtistName);
    }

    [Fact]
    public async Task RadioHitsComeFromTheChartsInChosenErasAndGenres()
    {
        var years = new HashSet<int>();
        var music = new FakeMusic
        {
            Hits = year => { years.Add(year); return [new(year, "Rock Hit", "R"), new(year, "Samba Hit", "S")]; },
            Known = hit => FakeMusic.Item(hit.Title + hit.Year, hit.Year, hit.Title == "Rock Hit" ? ["rock"] : ["unlisted", "samba"], song: hit.Title)
        };
        var choices = Choices.Default with { Popularity = Popularity.RadioHits, AllGenres = false, GenreIds = ["s1"], Eras = [1980] };
        for (int seed = 0; seed < 10; seed++)
        {
            var pick = Assert.Single((await Run(music, Ask(choices, [PickKind.Song]), seed)).Picks);
            Assert.Equal("s1", pick.GenreId);
            Assert.Contains("chart", pick.Reason);
        }
        Assert.All(years, year => Assert.InRange(year, 1980, 1989));
        Assert.Equal(0, music.Asked);
    }

    [Fact]
    public async Task ALostConnectionKeepsWhatWasFound()
    {
        int calls = 0;
        var music = new FakeMusic { Genre = (_, _, _) => ++calls > 1 ? throw new SourceException("gone") : [FakeMusic.Item()] };
        var result = await Run(music, Ask());
        Assert.Single(result.Picks);
        Assert.Contains("reach", result.Problem);
    }
}
