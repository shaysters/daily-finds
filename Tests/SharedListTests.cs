namespace DailyFinds;

/// <summary>What the Windows and Android versions both show and do.</summary>
public class SharedListTests
{
    private static readonly DateOnly Today = new(2026, 12, 28);

    [Fact]
    public void TodayHasARowForEverythingWantedAlsoWhatIsStillMissing()
    {
        using var folder = new TempFolder();
        var day = Sample.Day("2026-12-28", Sample.Pick()) with { Wanted = [PickKind.Album, PickKind.Song], OnThisDay = null, OnThisDayDone = false };
        var rows = new PickLists(new(folder.Path)).Today(day, Today);
        Assert.Equal(3, rows.Count);
        Assert.StartsWith("Song: Title by Artist", rows[0].Text);
        Assert.Equal("Album: still looking", rows[1].Text);
        Assert.Equal("On this day: still looking", rows[2].Text);
        Assert.True(rows[2].OnThisDay);
        Assert.Null(rows[1].Pick);
    }

    [Fact]
    public void FindsAreNewestFirstAndCanBeSearchedByKindNoteAndSender()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.SaveFinds([new(Sample.Pick(), Today, "for the train"), new(Sample.Pick(PickKind.Album, "2", "Record", "Band"), Today, "", "Andre")]);
        var lists = new PickLists(library);
        Assert.Equal(["Record", "Title"], lists.Finds("", null, "none").Select(row => row.Pick!.Title));
        Assert.Contains(", from Andre", lists.Finds("andre", null, "none")[0].Text);
        Assert.Contains("note: for the train", Assert.Single(lists.Finds("TRAIN", null, "none")).Text);
        Assert.Equal("Record", Assert.Single(lists.Finds("", PickKind.Album, "none")).Pick!.Title);
        Assert.Equal("No finds match.", Assert.Single(lists.Finds("zzz", null, "none")).Text);
        library.SaveFinds([]);
        Assert.Equal("none", Assert.Single(lists.Finds("zzz", null, "none")).Text);
    }

    [Fact]
    public void HistoryLeavesOutTheDayThatIsShowing()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        foreach (string date in new[] { "2026-12-26", "2026-12-27", "2026-12-28" }) library.AddDay(Sample.Day(date, Sample.Pick(id: date)));
        Assert.Equal(["2026-12-27", "2026-12-26"], new PickLists(library).History(Today, Today).Where(row => !row.OnThisDay).Select(row => row.Pick!.Id));
        Assert.Equal(["2026-12-26"], new PickLists(library).History(Today, new(2026, 12, 27)).Where(row => !row.OnThisDay).Select(row => row.Pick!.Id));
    }

    [Fact]
    public void SavingAFindAgainOnlyChangesItsNote()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        Assert.True(library.Keep(Sample.Pick(), Today, "one"));
        Assert.False(library.Keep(Sample.Pick(), Today.AddDays(1), "two"));
        var find = Assert.Single(library.Finds);
        Assert.Equal(("two", Today), (find.Note, find.Found));
    }

    [Fact]
    public void AFindFromAFriendIsKnownByItsNameToo()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.Keep(Sample.Pick(id: "other"), Today, "");
        Assert.True(library.HasFind(Sample.Pick(id: "new")));
        Assert.False(library.HasFind(Sample.Pick(PickKind.Album, id: "new")));
        Assert.False(library.HasFind(Sample.Pick(id: "new", title: "Something else")));
    }

    [Fact]
    public void BlockingTheSameThingAgainReplacesTheOldRule()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.Never(new(BlockTarget.Genre, "g1", "polka"));
        library.Never(new(BlockTarget.Genre, "g1", "polka", Wider: true));
        Assert.True(Assert.Single(library.Blocks).Wider);
        Assert.Equal("Genre: polka, with subgenres", library.Blocks[0].Text);
    }

    private static TickModel Model(bool all = false, params string[] chosen) => TickModel.Of(new GenreCatalogue(
    [
        new("r", "rock", "Rock", [], 900, null), new("i", "indie rock", "Rock", ["r"], 500, null), new("s", "shoegaze", "Rock", ["i"], 300, null),
        new("b", "blues", "Blues", [], 400, null), new("br", "blues rock", "Rock", ["b", "r"], 100, null)
    ]), all, chosen.ToHashSet());

    [Fact]
    public void AFamilyListsGenresUnderTheirParents()
    {
        var rows = Model().In("Rock");
        Assert.Equal(["rock", "blues rock", "indie rock", "shoegaze"], rows.Select(row => row.Item.Name));
        Assert.Equal([0, 1, 1, 2], rows.Select(row => row.Depth));
        Assert.Equal([null, "rock", "rock", "indie rock"], rows.Select(row => row.Under));
    }

    [Fact]
    public void TickingAlsoTicksEverythingBelowButNothingAbove()
    {
        var model = Model();
        model.Set("i", true);
        Assert.Equal(["i", "s"], model.Chosen.Order());
        Assert.Equal("Rock, 2 of 4", model.GroupText("Rock"));
        Assert.Equal("Blues, none of 1", model.GroupText("Blues"));
        model.Set("i", false);
        Assert.Empty(model.Chosen);
    }

    [Fact]
    public void AllMeansEveryBoxIsTicked()
    {
        var model = Model(all: true);
        Assert.True(model.All);
        Assert.Equal("Rock, all of 4", model.GroupText("Rock"));
        model.SetGroup("Rock", false);
        Assert.False(model.All);
        Assert.Equal(["b"], model.Chosen);
        model.SetAll(true);
        Assert.True(model.All);
    }

    [Fact]
    public void ASearchPutsTheWholeNameFirstThenBeginningsThenTheRest()
    {
        Assert.Equal(["blues", "blues rock"], Model().Search("Blues").Select(row => row.Item.Name));
        Assert.Equal(["rock", "indie rock", "blues rock"], Model().Search(" rock ").Select(row => row.Item.Name));
        Assert.Empty(Model().Search("zz"));
        Assert.Empty(Model().Search("  "));
    }

    [Fact]
    public void ChoicesThatLeaveNothingAreExplained()
    {
        var good = Choices.Default;
        Assert.Null(good.Problem);
        Assert.Equal("Choose at least one of song, artist or album.", (good with { Kinds = [] }).Problem);
        Assert.Equal("Choose at least one genre.", (good with { AllGenres = false }).Problem);
        Assert.Equal("Choose at least one country.", (good with { AllCountries = false }).Problem);
        Assert.Equal("Choose at least one era.", (good with { Eras = [] }).Problem);
        Assert.Equal("Choose at least one platform.", (good with { Platforms = [] }).Problem);
    }

    [Theory]
    [InlineData("2026-12-28T10:00", 0, 0, "2026-12-29T00:00")]
    [InlineData("2026-12-28T08:59", 9, 0, "2026-12-28T09:00")]
    [InlineData("2026-12-28T09:00", 9, 0, "2026-12-29T09:00")]
    public void TheNextDayStartsAtTheChosenTime(string now, int hour, int minute, string next) =>
        Assert.Equal(DateTime.Parse(next), DayNotice.Next(DateTime.Parse(now), new(hour, minute)));
}
