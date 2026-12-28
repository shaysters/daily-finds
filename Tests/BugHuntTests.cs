namespace DailyFinds;

public class BugHuntTests
{
    private static readonly GenreCatalogue Genres = new([new("r1", "rock", "Rock", [], 1000, null), new("t1", "tiny", "Rock", [], 0, null)]);
    private static readonly CountryCatalogue Places = new([new("GH", "Ghana", "Africa", ["aka"], 670)]);

    [Theory]
    [InlineData("Choices.json")]
    [InlineData("Blocks.json")]
    public async Task NothingIsChosenWhileTheChoicesCannotBeRead(string file)
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File(file), "broken");
        var library = new Library(folder.Path);
        var days = new DayService(library, new Picker(FakeMusic.Endless(), Genres, new Random(1)), Genres, new FastClock());
        var result = await days.GetToday(CancellationToken.None);
        Assert.Null(result.Day);
        Assert.Equal(DayService.Unreadable, result.Problem);
        await days.PrepareTomorrow(CancellationToken.None);
        Assert.Empty(library.Days);
        Assert.Null(library.Prepared);
    }

    [Fact]
    public async Task ADayAlreadyShownStaysWhenTheChoicesBreak()
    {
        using var folder = new TempFolder();
        new Library(folder.Path).AddDay(Sample.Day("2026-12-27", Sample.Pick()));
        File.WriteAllText(folder.File("Choices.json"), "broken");
        var library = new Library(folder.Path);
        var days = new DayService(library, new Picker(FakeMusic.Endless(), Genres, new Random(1)), Genres, new FastClock());
        Assert.Single((await days.GetToday(CancellationToken.None)).Day!.Picks);
        Assert.Equal(DayService.Unreadable, await days.FillMissing(CancellationToken.None));
        Assert.Single(library.Days[0].Picks);
    }

    [Fact]
    public async Task AFileLockedForAMomentIsStillRead()
    {
        // Only Windows keeps others out of an open file.
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TempFolder();
        new Library(folder.Path).SaveChoices(Choices.Default with { Kinds = [PickKind.Album] });
        var held = new FileStream(folder.File("Choices.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Run(async () => { await Task.Delay(400); held.Dispose(); });
        var library = new Library(folder.Path);
        await release;
        Assert.Empty(library.DamagedFiles);
        Assert.Equal([PickKind.Album], library.Choices.Kinds);
    }

    [Fact]
    public async Task RareGenresAloneAlsoWorkWithChosenCountries()
    {
        var music = new FakeMusic { Country = _ => [FakeMusic.Item(tags: ["tiny"])] };
        var choices = Choices.Default with { AllGenres = false, GenreIds = ["t1"], AllCountries = false, CountryCodes = ["GH"] };
        var found = await new Picker(music, Genres, new Random(1), Places).Pick(new(new(2026, 12, 27), [PickKind.Song], choices, [], [], false), CancellationToken.None);
        Assert.Equal("tiny", Assert.Single(found.Picks).GenreName);
    }

    [Fact]
    public async Task ACorrectedClockDoesNotHoldUpTheSearch()
    {
        var clock = new FastClock();
        var http = new Http(new FakeWeb().Text("musicbrainz", "{}"), clock);
        await http.Json("https://musicbrainz.org/a", CancellationToken.None);
        clock.Set(clock.GetUtcNow().AddHours(-3));
        long before = clock.GetTimestamp();
        await http.Json("https://musicbrainz.org/b", CancellationToken.None);
        Assert.True(clock.GetElapsedTime(before) < TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheAdviceFitsWhatWasSearched(bool hits, bool surprise)
    {
        var choices = Choices.Default with { AllGenres = false, GenreIds = ["t1"], AllCountries = surprise, Popularity = hits ? Popularity.RadioHits : Popularity.Balanced };
        var found = await new Picker(new FakeMusic(), Genres, new Random(1), Places).Pick(new(new(2026, 12, 27), [PickKind.Song], choices, [], [], surprise), CancellationToken.None);
        Assert.DoesNotContain("countries", found.Problem);
        Assert.Contains(hits ? "hit" : "surprise", found.Problem);
        if (surprise) Assert.DoesNotContain("more genres", found.Problem);
    }

    [Fact]
    public void TheFullSongPrefersAnExactPage()
    {
        var choices = Choices.Default with { Platforms = ["Spotify", "Tidal"], DefaultPlatform = "Spotify" };
        Pick With(params (string Platform, string Address)[] links) => Sample.Pick(links: links.ToDictionary(link => link.Platform, link => link.Address));
        var spotify = ("Spotify", "https://open.spotify.com/track/1");
        var tidal = ("Tidal", "https://tidal.com/track/1");
        var deezer = ("Deezer", "https://www.deezer.com/track/1");
        var tube = ("YouTube", "https://www.youtube.com/watch?v=1");
        Assert.Equal("Spotify", Platforms.Full(choices, With(tube, tidal, spotify)));
        Assert.Equal("Tidal", Platforms.Full(choices, With(tube, tidal)));
        Assert.Equal("YouTube", Platforms.Full(choices, With(deezer, tube)));
        Assert.Equal("Deezer", Platforms.Full(choices, With(deezer)));
        Assert.Equal("Spotify", Platforms.Full(choices, With()));
        Assert.Equal("Spotify", Platforms.Full(choices, With(("Deezer", "https://evil.example/1"))));
    }
}
