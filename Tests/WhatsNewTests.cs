namespace DailyFinds;

public class WhatsNewTests
{
    private const string Log = "# Changelog\n\n## 1.0.3 - 2026-12-29\n\n- Third `thing`.\n\n## Mac 0.9.2 - 2026-12-29\n\n- For **Mac**.\n\n## 1.0.2 - 2026-12-28\n\n- Second thing.\n\n## 1.0.1 - 2026-12-28\n\n- First thing.\n";

    [Fact]
    public void OnlyWhatThisAppGotSinceLastTimeIsTold()
    {
        Assert.Equal("Version 1.0.3:\n- Third thing.\n\nVersion 1.0.2:\n- Second thing.", WhatsNew.Since(Log, "", new(1, 0, 1), new(1, 0, 3)));
        Assert.Equal("Version 0.9.2:\n- For Mac.", WhatsNew.Since(Log, "Mac", new(0, 9, 0), new(0, 9, 2)));
        Assert.Equal("", WhatsNew.Since(Log, "", new(1, 0, 3), new(1, 0, 3)));
        Assert.Equal("Version 1.0.2:\n- Second thing.", WhatsNew.Since(Log, "", new(1, 0, 1), new(1, 0, 2, 0)));
    }

    [Fact]
    public void ItIsToldOnceAfterAnUpdateAndNeverToSomeoneNew()
    {
        using var saved = new TempLibrary();
        var version = Version.Parse(AppInfo.Version);
        Assert.Null(WhatsNew.Take(saved.Library, "", version));
        saved.Library.SaveChoices(Choices.Default);
        Assert.Null(WhatsNew.Take(saved.Library, "", version));

        // Versions before this one kept no note of what was seen.
        using var older = new TempLibrary();
        older.Library.SaveChoices(Choices.Default);
        string? told = WhatsNew.Take(older.Library, "", version);
        Assert.StartsWith($"{AppInfo.Name} has been updated to version {AppInfo.Version}.\n\nVersion {AppInfo.Version}:\n- ", told);
        Assert.DoesNotContain("Version 1.0.2", told);
        Assert.Null(WhatsNew.Take(older.Library, "", version));
    }

    [Theory, InlineData(""), InlineData("Mac"), InlineData("Linux"), InlineData("Android")]
    public void EveryAppHasNotesForItsNewestVersion(string app) => Assert.Contains("\n- ", WhatsNew.Now(app, app == "" ? Version.Parse(AppInfo.Version) : new(0, 9, 2)));

    [Fact]
    public void AnOfferSaysWhatChangedAndNotHowToInstall()
    {
        Assert.Equal("- **A** thing.\n\nTell me.".Replace("**", ""), WhatsNew.Plain("- **A** thing.\r\n\r\nTell me.\r\n\r\n## Install\r\n\r\nOpen it.\r\n\r\n- [Donate with PayPal](https://x)"));
        Assert.Equal("There are no notes for this version.", WhatsNew.Plain(" \n"));
    }
}

public class OnThisDayChoiceTests
{
    private static readonly DateOnly Day = new(2026, 12, 27);

    [Fact]
    public async Task WithoutItNoRowAndNoSearch()
    {
        using var saved = new TempLibrary();
        saved.Library.SaveChoices(Choices.Default with { OnThisDay = false });
        var lists = new PickLists(saved.Library);
        Assert.DoesNotContain(lists.Today(null, Day), row => row.OnThisDay);
        saved.Library.AddDay(new(Day, false, [PickKind.Song], [Sample.Pick()], null, false));
        Assert.DoesNotContain(lists.Today(saved.Library.Day(Day), Day), row => row.OnThisDay);
        var clock = new FastClock(new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
        var genres = GenreCatalogue.Load();
        await new DayService(saved.Library, new Picker(new FakeMusic(), genres, new Random(1)), genres, clock).FillMissing(default);
        var day = saved.Library.Day(Day)!;
        Assert.True(day.Complete);
        // Wanting it again starts with the next day, and this one does not claim that a search found nothing.
        saved.Library.SaveChoices(Choices.Default);
        Assert.DoesNotContain(lists.Today(day, Day), row => row.OnThisDay);
        Assert.Contains(lists.Today(null, Day), row => row.OnThisDay);
    }

    [Fact]
    public void AnAlbumThatIsThereStays()
    {
        using var saved = new TempLibrary();
        saved.Library.SaveChoices(Choices.Default with { OnThisDay = false });
        Assert.Contains(new PickLists(saved.Library).Today(new(Day, false, [], [], Sample.Pick(PickKind.Album), true), Day), row => row.OnThisDay);
    }
}

internal sealed class TempLibrary : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("DailyFindsTest-").FullName;
    internal Library Library { get; }
    internal TempLibrary() => Library = new(folder);
    public void Dispose() => Directory.Delete(folder, true);
}
