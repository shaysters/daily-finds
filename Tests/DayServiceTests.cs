namespace DailyFinds;

public class DayServiceTests : IDisposable
{
    private static readonly GenreCatalogue Genres = new([
        new("r1", "rock", "Rock", [], 1000, null), new("j1", "jazz", "Jazz", [], 1000, null),
        new("s1", "samba", "Brazilian", [], 1000, null), new("f1", "folk", "Folk", [], 1000, null)]);
    private readonly TempFolder folder = new();
    private readonly FastClock clock = new();
    private readonly FakeMusic music = FakeMusic.Endless();
    private Library library;
    private int seed;

    public DayServiceTests() => library = new Library(folder.Path);
    public void Dispose() => folder.Dispose();

    private DayService Service()
    {
        var random = new Random(++seed);
        return new(library, new Picker(music, Genres, random), Genres, clock);
    }

    private static string Ids(DayPicks? day) => string.Join(",", day!.Picks.Select(pick => pick.Kind + pick.Id)) + "|" + day.OnThisDay?.Id;
    private static Task<DayResult> Get(DayService service) => service.GetToday(CancellationToken.None);
    private void Go(string date) => clock.Set(DateTimeOffset.Parse(date + "T12:00:00Z"));

    [Fact]
    public async Task TodayNeverChanges()
    {
        var first = (await Get(Service())).Day!;
        string expected = Ids(first);
        Assert.Equal(3, first.Picks.Count);

        async Task Same() { library = new Library(folder.Path); Assert.Equal(expected, Ids((await Get(Service())).Day)); }
        await Same();
        foreach (var choices in new[]
        {
            Choices.Default with { Kinds = [PickKind.Album] }, Choices.Default with { AllGenres = false, GenreIds = ["s1"] },
            Choices.Default with { Eras = [1950] }, Choices.Default with { Popularity = Popularity.RadioHits },
            Choices.Default with { Lyrics = LyricsChoice.ExplicitOnly }, Choices.Default with { SurpriseOn = [.. Enum.GetValues<DayOfWeek>()] },
            Choices.Default with { AllCountries = false, CountryCodes = ["GH"] }, Choices.Default with { NativeLanguage = true }, Choices.Default with { LocalArtists = false }
        })
        {
            library.SaveChoices(choices);
            await Same();
        }
        library.SaveChoices(Choices.Default);
        foreach (var pick in first.Picks)
        {
            library.SaveBlocks([new(BlockTarget.Song, pick.Id, pick.Title), new(BlockTarget.Artist, pick.ArtistIds[0], pick.ArtistName, true), new(BlockTarget.Genre, pick.GenreId, pick.GenreName, true, true)]);
            await Same();
            await Service().FillMissing(CancellationToken.None);
            Assert.Equal(expected.Split('|')[0], Ids(library.Days[0]).Split('|')[0]);
        }
    }

    [Theory]
    [InlineData("2026-12-29")]
    [InlineData("2027-01-01")]
    public async Task ADayThatWasPreparedButNotOpenedKeepsItsPicks(string opened)
    {
        // An iPhone may already have named them in a notification.
        await Get(Service());
        await Service().PrepareTomorrow(CancellationToken.None);
        var promised = library.Prepared!.Day;
        Go(opened);
        library = new Library(folder.Path);
        var service = Service();
        await Get(service);
        await service.PrepareTomorrow(CancellationToken.None);
        await service.FillMissedDays(CancellationToken.None);
        Assert.Equal(Ids(promised), Ids(library.Day(promised.Date)));
        Assert.True(library.Day(promised.Date)!.OnThisDayDone);
        Assert.Equal(DateOnly.Parse(opened).DayNumber - DateOnly.Parse("2026-12-27").DayNumber + 1, library.Days.Count);
    }

    [Fact]
    public async Task WhatAnOlderVersionPreparedIsStillShown()
    {
        library.SaveBlocks([new(BlockTarget.Artist, "zz", "Someone"), new(BlockTarget.Song, "yy", "Something")]);
        await Get(Service());
        await Service().PrepareTomorrow(CancellationToken.None);
        // Up to 1.0.3, what is never wanted was noted in the order it was added.
        string print = library.Prepared!.Fingerprint;
        int at = print.IndexOf("\"Blocks\":", StringComparison.Ordinal);
        library.SavePrepared(library.Prepared with { Fingerprint = string.Concat(print.AsSpan(0, at), "\"Blocks\":", System.Text.Json.JsonSerializer.Serialize(library.Blocks), "}") });
        Assert.NotEqual(print, library.Prepared.Fingerprint);
        var promised = library.Prepared.Day;
        Go(promised.Date.ToString("yyyy-MM-dd"));
        library = new Library(folder.Path);
        Assert.Equal(Ids(promised), Ids(Service().Ready()));
    }

    [Fact]
    public async Task ADayPreparedForOtherChoicesIsNotKept()
    {
        await Get(Service());
        await Service().PrepareTomorrow(CancellationToken.None);
        var date = library.Prepared!.Day.Date;
        library.SaveChoices(Choices.Default with { Kinds = [PickKind.Album] });
        Go("2026-12-29");
        await Get(Service());
        Assert.Null(library.Day(date));
    }

    [Fact]
    public async Task AMissedDayNeverTakesWhatTomorrowPromised()
    {
        await Get(Service());
        Go("2026-12-30");
        var service = Service();
        await Get(service);
        await service.PrepareTomorrow(CancellationToken.None);
        var promised = library.Prepared!.Day;
        // From here on, the services only know what was promised.
        music.Genre = (_, _, _) => [.. promised.Picks.Where(pick => pick.Kind == PickKind.Song).Select(pick => FakeMusic.Item(pick.Id))];
        await service.FillMissedDays(CancellationToken.None);
        var artists = promised.Picks.SelectMany(pick => pick.ArtistIds).ToHashSet();
        Assert.DoesNotContain(library.Days, day => day.Picks.Any(pick => pick.ArtistIds.Any(artists.Contains)));
    }

    [Fact]
    public async Task MovingTheClockChangesNothing()
    {
        string first = Ids((await Get(Service())).Day);
        Go("2026-12-28");
        string second = Ids((await Get(Service())).Day);
        Assert.NotEqual(first, second);
        Go("2026-12-27");
        Assert.Equal(first, Ids((await Get(Service())).Day));
        Go("2026-12-20");
        Assert.Equal(second, Ids((await Get(Service())).Day));
        Assert.Equal(2, library.Days.Count);
        Go("2026-12-28");
        Assert.Equal(second, Ids((await Get(Service())).Day));
    }

    [Fact]
    public async Task TomorrowIsReadyWithoutAConnection()
    {
        var service = Service();
        await Get(service);
        await service.PrepareTomorrow(CancellationToken.None);
        string ready = Ids(library.Prepared!.Day);
        Go("2026-12-28");
        music.Genre = (_, _, _) => throw new SourceException("offline");
        Assert.Equal(ready.Split('|')[0], Ids(Service().Ready()).Split('|')[0]);
        Assert.Null(library.Prepared);
    }

    [Fact]
    public async Task ABlockMadeTodayHoldsTomorrow()
    {
        var service = Service();
        await Get(service);
        await service.PrepareTomorrow(CancellationToken.None);
        var hidden = library.Prepared!.Day.Picks[0];
        library.SaveBlocks([new(BlockTarget.Artist, hidden.ArtistIds[0], hidden.ArtistName)]);
        Go("2026-12-28");
        var tomorrow = (await Get(Service())).Day!;
        Assert.Equal(3, tomorrow.Picks.Count);
        Assert.DoesNotContain(tomorrow.Picks, pick => pick.ArtistIds[0] == hidden.ArtistIds[0]);
    }

    [Fact]
    public async Task PreparingAgainAfterAChangeRebuilds()
    {
        var service = Service();
        await Get(service);
        await service.PrepareTomorrow(CancellationToken.None);
        string before = Ids(library.Prepared!.Day);
        await service.PrepareTomorrow(CancellationToken.None);
        Assert.Equal(before, Ids(library.Prepared!.Day));
        library.SaveChoices(Choices.Default with { DefaultPlatform = "Spotify" });
        await service.PrepareTomorrow(CancellationToken.None);
        Assert.Equal(before, Ids(library.Prepared!.Day));
        library.SaveChoices(Choices.Default with { AllGenres = false, GenreIds = ["s1"]});
        await service.PrepareTomorrow(CancellationToken.None);
        Assert.All(library.Prepared!.Day.Picks, pick => Assert.Equal("s1", pick.GenreId));
    }

    [Fact]
    public async Task ALostConnectionKeepsWhatWasFoundAndFillsTheRestLater()
    {
        int calls = 0;
        music.Genre = (_, _, _) => ++calls > 1 ? throw new SourceException("gone") : [FakeMusic.Item()];
        var service = Service();
        var result = await Get(service);
        string song = Assert.Single(result.Day!.Picks).Id;
        Assert.NotNull(result.Problem);

        var filled = new List<DayPicks>();
        service.DayFilled += filled.Add;
        music.Genre = (_, _, _) => [FakeMusic.Item()];
        await service.FillMissing(CancellationToken.None);
        Assert.Equal(3, library.Days[0].Picks.Count);
        Assert.Equal(song, library.Days[0].Picks[0].Id);
        Assert.True(library.Days[0].Complete);
        Assert.NotEmpty(filled);
    }

    [Fact]
    public async Task WithNothingFoundNothingIsStored()
    {
        music.Genre = (_, _, _) => throw new SourceException("offline");
        var result = await Get(Service());
        Assert.Null(result.Day);
        Assert.Contains("reach", result.Problem);
        Assert.Empty(library.Days);
    }

    [Theory]
    [InlineData("2026-12-28", 0)]
    [InlineData("2027-01-03", 6)]
    [InlineData("2027-01-26", 7)]
    public async Task MissedDaysAreFilledUpToSeven(string next, int missed)
    {
        await Get(Service());
        Go(next);
        var service = Service();
        await Get(service);
        await service.FillMissedDays(CancellationToken.None);
        await service.FillMissedDays(CancellationToken.None);
        Assert.Equal(missed + 2, library.Days.Count);
        var today = DateOnly.Parse(next);
        Assert.Equal(Enumerable.Range(0, missed + 1).Select(back => today.AddDays(-back)), library.Days.Reverse().Take(missed + 1).Select(day => day.Date));
        var everything = library.Days.SelectMany(day => day.Picks).ToArray();
        Assert.Equal(everything.Length, everything.SelectMany(pick => pick.ArtistIds).Distinct().Count());
    }

    [Fact]
    public async Task AFirstRunHasNoMissedDays()
    {
        var service = Service();
        await Get(service);
        await service.FillMissedDays(CancellationToken.None);
        Assert.Single(library.Days);
    }

    [Fact]
    public void SurprisesOnlyComeOnTheDaysTheUserChose()
    {
        var service = Service();
        var some = Choices.Default with { AllGenres = false, GenreIds = ["s1"], SurpriseOn = [DayOfWeek.Friday, DayOfWeek.Sunday] };
        DayOfWeek[] Days(Choices choices) => [.. Enumerable.Range(0, 7).Select(day => new DateOnly(2026, 12, 21).AddDays(day)).Where(date => service.IsSurprise(choices, date)).Select(date => date.DayOfWeek)];
        Assert.Equal([DayOfWeek.Friday, DayOfWeek.Sunday], Days(some));
        Assert.Empty(Days(some with { SurpriseOn = [] }));
        Assert.Empty(Choices.Default.SurpriseOn);
        Assert.Empty(Days(some with { AllGenres = true }));
        library.SaveBlocks([new(BlockTarget.Genre, "r1", "rock"), new(BlockTarget.Genre, "j1", "jazz"), new(BlockTarget.Genre, "f1", "folk")]);
        Assert.Empty(Days(some));
    }

    [Fact]
    public async Task OnThisDaySkipsBlocksAndThenStays()
    {
        music.OfDay = _ => [new("a", "A", "X", 1970), new("b", "B", "Y", 1980)];
        library.SaveBlocks([new(BlockTarget.Artist, "artist-a", "Artist a")]);
        var service = Service();
        await Get(service);
        await service.FillMissing(CancellationToken.None);
        Assert.Equal("b", library.Days[0].OnThisDay!.Id);
        Assert.Contains("1980", library.Days[0].OnThisDay!.Reason);
        music.OfDay = _ => [new("c", "C", "Z", 1990)];
        await service.FillMissing(CancellationToken.None);
        Assert.Equal("b", library.Days[0].OnThisDay!.Id);
    }

    [Fact]
    public async Task ADayWithNoOldAlbumIsStillFinished()
    {
        var service = Service();
        await Get(service);
        await service.FillMissing(CancellationToken.None);
        Assert.Null(library.Days[0].OnThisDay);
        Assert.True(library.Days[0].Complete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASurpriseDayStillFillsWhenEveryGenreIsTicked(bool all)
    {
        library.SaveChoices(Choices.Default with { AllGenres = false, GenreIds = ["s1"], SurpriseOn = [.. Enum.GetValues<DayOfWeek>()] });
        int calls = 0;
        music.Genre = (_, _, _) => ++calls > 1 ? throw new SourceException("gone") : [FakeMusic.Item()];
        var service = Service();
        var first = (await Get(service)).Day!;
        Assert.True(first.Surprise);
        string song = Assert.Single(first.Picks).Id;
        library.SaveChoices(library.Choices with { AllGenres = all, GenreIds = ["r1", "j1", "s1", "f1"] });
        music.Genre = (_, _, _) => [FakeMusic.Item()];
        await service.FillMissing(CancellationToken.None);
        Assert.Equal(3, library.Days[0].Picks.Count);
        Assert.Equal(song, library.Days[0].Picks[0].Id);
    }

    [Fact]
    public async Task AClockSetFarAheadDoesNotHoldTheAppThere()
    {
        string first = Ids((await Get(Service())).Day);
        Go("2027-03-01");
        string ahead = Ids((await Get(Service())).Day);
        await Service().FillMissedDays(CancellationToken.None);
        Go("2026-12-27");
        Assert.Equal(first, Ids((await Get(Service())).Day));
        Go("2026-12-28");
        var service = Service();
        var next = (await Get(service)).Day!;
        Assert.Equal(new DateOnly(2026, 12, 28), next.Date);
        Assert.Equal(3, next.Picks.Count);
        await service.PrepareTomorrow(CancellationToken.None);
        Assert.Equal(new DateOnly(2026, 12, 29), library.Prepared!.Day.Date);
        // What was shown for the far date is still what that date gets.
        Go("2027-03-01");
        Assert.Equal(ahead, Ids((await Get(Service())).Day));
    }

    private void At(string time) => clock.Set(DateTimeOffset.Parse(time + "Z"));
    private static readonly Choices Evening = Choices.Default with { NewDayAt = new(18, 0) };

    [Fact]
    public async Task NewPicksComeAtTheChosenTime()
    {
        library.SaveChoices(Evening);
        At("2026-12-27T18:00:00");
        string first = Ids((await Get(Service())).Day);
        foreach (string time in new[] { "2026-12-27T23:59:59", "2026-12-28T00:00:00", "2026-12-28T17:59:59" })
        {
            At(time);
            Assert.Equal(first, Ids((await Get(Service())).Day));
        }
        At("2026-12-28T18:00:00");
        Assert.NotEqual(first, Ids((await Get(Service())).Day));
        Assert.Equal(2, library.Days.Count);
    }

    [Fact]
    public async Task TheFirstPicksDoNotWaitForTheChosenTime()
    {
        library.SaveChoices(Evening);
        At("2026-12-27T10:00:00");
        string first = Ids((await Get(Service())).Day);
        Assert.Equal(3, library.Days[0].Picks.Count);
        At("2026-12-27T18:00:00");
        Assert.NotEqual(first, Ids((await Get(Service())).Day));
    }

    [Fact]
    public async Task ChangingTheTimeNeverTakesPicksBack()
    {
        At("2026-12-26T12:00:00");
        await Get(Service());
        At("2026-12-27T12:00:00");
        string first = Ids((await Get(Service())).Day);
        library.SaveChoices(Evening);
        Assert.Equal(first, Ids((await Get(Service())).Day));
        At("2026-12-28T10:00:00");
        Assert.Equal(first, Ids((await Get(Service())).Day));
        // Midnight has already passed, so the new day comes now, and going back to the evening keeps it.
        library.SaveChoices(Choices.Default);
        string second = Ids((await Get(Service())).Day);
        Assert.NotEqual(first, second);
        library.SaveChoices(Evening);
        Assert.Equal(second, Ids((await Get(Service())).Day));
        Assert.Equal(3, library.Days.Count);
    }

    [Theory]
    [InlineData("2026-03-08T01:59:00-05:00", 7)]
    [InlineData("2026-03-08T03:00:00-04:00", 8)]
    [InlineData("2026-03-09T02:30:00-04:00", 9)]
    public void AClockChangeDoesNotSkipADay(string now, int day)
    {
        // 2:30 does not exist on this spring night.
        library.SaveChoices(Choices.Default with { NewDayAt = new(2, 30) });
        Assert.Equal(new DateOnly(2026, 3, day), DayService.DayAt(DateTimeOffset.Parse(now), library));
    }

    [Fact]
    public void ChoicesSavedBeforeThisExistedStillCount()
    {
        library.SaveChoices(Choices.Default with { DefaultPlatform = "Tidal", Notify = true });
        string file = Path.Combine(folder.Path, "Choices.json"), text = File.ReadAllText(file);
        Assert.Contains("\"NewDayAt\":\"00:00:00\"", text);
        File.WriteAllText(file, text.Replace("\"NewDayAt\":\"00:00:00\"", "\"NotifyAt\":\"09:00:00\""));
        var again = new Library(folder.Path);
        Assert.Empty(again.DamagedFiles);
        Assert.Equal("Tidal", again.Choices.DefaultPlatform);
        Assert.True(again.Choices.Notify);
        Assert.Equal(TimeOnly.MinValue, again.Choices.NewDayAt);
    }
}
