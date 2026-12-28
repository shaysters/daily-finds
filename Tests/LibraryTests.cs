using System.Collections.Immutable;

namespace DailyFinds;

public class LibraryTests
{
    [Fact]
    public void EverythingSurvivesARestart()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        Assert.False(library.HasChoices);
        var pick = Sample.Pick(title: "幸福論 & \"More\"", links: new() { ["Deezer"] = "https://www.deezer.com/track/1" });
        library.AddDay(Sample.Day("2026-12-27", pick));
        library.SaveFinds([new Find(pick, new(2026, 12, 27), "Loved it")]);
        library.SaveBlocks([new Block(BlockTarget.Genre, "g2", "polka", true, false)]);
        library.SaveChoices(Choices.Default with { AllGenres = false, GenreIds = ["g1"], Eras = [0, 1990], Lyrics = LyricsChoice.NonExplicitOnly });
        library.MarkActive(new(2026, 12, 27));
        library.SavePrepared(new Prepared("abc", Sample.Day("2026-12-28")));

        var again = new Library(folder.Path);
        Assert.True(again.HasChoices);
        Assert.Equal(pick.Title, Assert.Single(Assert.Single(again.Days).Picks).Title);
        Assert.Equal("https://www.deezer.com/track/1", again.Days[0].Picks[0].Links["Deezer"]);
        Assert.Equal("Loved it", Assert.Single(again.Finds).Note);
        Assert.Equal(new Block(BlockTarget.Genre, "g2", "polka", true, false), Assert.Single(again.Blocks));
        Assert.Equal(["g1"], again.Choices.GenreIds);
        Assert.Equal([0, 1990], again.Choices.Eras.Order());
        Assert.Equal(LyricsChoice.NonExplicitOnly, again.Choices.Lyrics);
        Assert.Equal([new DateOnly(2026, 12, 27)], again.ActiveDates);
        Assert.Equal("abc", again.Prepared!.Fingerprint);
        Assert.Empty(again.DamagedFiles);
    }

    [Fact]
    public void AStoredDayCannotBeAddedAgain()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.AddDay(Sample.Day("2026-12-27", Sample.Pick(id: "1")));
        Assert.Throws<InvalidOperationException>(() => library.AddDay(Sample.Day("2026-12-27", Sample.Pick(id: "2"))));
        Assert.Equal("1", library.Days[0].Picks[0].Id);
    }

    [Fact]
    public void FillingADayAddsOnlyWhatIsMissing()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        var date = new DateOnly(2026, 12, 27);
        library.AddDay(Sample.Day("2026-12-27", Sample.Pick(PickKind.Song, "1")));
        library.FillDay(date, [Sample.Pick(PickKind.Album, "2")], null);
        Assert.Equal([PickKind.Song, PickKind.Album], library.Days[0].Picks.Select(pick => pick.Kind));
        Assert.False(library.Days[0].Complete);
        Assert.Throws<InvalidOperationException>(() => library.FillDay(date, [Sample.Pick(PickKind.Song, "3")], null));
        library.FillDay(date, [Sample.Pick(PickKind.Artist, "4")], null, onThisDayDone: true);
        Assert.True(new Library(folder.Path).Days[0].Complete);
        Assert.Equal("1", library.Days[0].Picks[0].Id);
    }

    [Fact]
    public void OnThisDayCannotBeReplaced()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        var date = new DateOnly(2026, 12, 27);
        library.AddDay(Sample.Day("2026-12-27"));
        library.FillDay(date, [], Sample.Pick(PickKind.Album, "9"), true);
        Assert.Throws<InvalidOperationException>(() => library.FillDay(date, [], Sample.Pick(PickKind.Album, "8"), true));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[null]")]
    [InlineData("[{\"Name\":\"nonsense\"}]")]
    public void ADamagedFileIsKeptAndNeverOverwritten(string damage)
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("Finds.json"), damage);
        var library = new Library(folder.Path);
        Assert.Equal(["Finds.json"], library.DamagedFiles);
        Assert.Empty(library.Finds);
        Assert.Throws<InvalidDataException>(() => library.SaveFinds([]));
        Assert.Equal(damage, File.ReadAllText(folder.File("Finds.json")));
        library.SaveBlocks([new Block(BlockTarget.Genre, "g1", "dream pop")]);
    }

    [Fact]
    public void AFailedSaveLeavesTheOldFileAndTheOldList()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.SaveBlocks([new Block(BlockTarget.Genre, "g1", "dream pop")]);
        if (OperatingSystem.IsWindows())
            using (new FileStream(folder.File("Blocks.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<Exception>(() => library.SaveBlocks([]));
        else
        {
            // An open file stops nothing on a Mac. A folder that cannot be written to does.
            var mode = File.GetUnixFileMode(folder.Path);
            File.SetUnixFileMode(folder.Path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try { Assert.ThrowsAny<Exception>(() => library.SaveBlocks([])); }
            finally { File.SetUnixFileMode(folder.Path, mode); }
        }
        Assert.Single(library.Blocks);
        Assert.Single(new Library(folder.Path).Blocks);
        Assert.Equal([folder.File("Blocks.json")], Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void DefaultsLeaveEverythingOpen()
    {
        var choices = Choices.Default;
        Assert.Equal([PickKind.Song, PickKind.Artist, PickKind.Album], choices.Kinds);
        Assert.True(choices.AllGenres);
        Assert.True(choices.AllEras);
        Assert.Equal(Popularity.Balanced, choices.Popularity);
        Assert.Equal(LyricsChoice.Any, choices.Lyrics);
        Assert.False(choices.Notify);
    }

    [Theory]
    [InlineData(1949, 0)]
    [InlineData(1950, 1950)]
    [InlineData(1999, 1990)]
    [InlineData(2026, 2020)]
    public void YearsFallInTheRightEra(int year, int era) => Assert.Equal(era, Choices.EraOf(year));

    [Fact]
    public void WhatWasOnceLikedIsLeftAlone()
    {
        // Early versions could be told more or less of something. The file may still be there, in any state.
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("Boosts.json"), "damaged");
        Assert.Empty(new Library(folder.Path).DamagedFiles);
        Assert.Equal("damaged", File.ReadAllText(folder.File("Boosts.json")));
    }
}
