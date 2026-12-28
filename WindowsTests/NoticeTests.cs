namespace DailyFinds;

public class NoticeTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("2026-12-26", true)]
    [InlineData("2026-12-27", false)]
    // One day ahead is only a trip across time zones. Further ahead, the clock was wrong.
    [InlineData("2026-12-28", false)]
    [InlineData("2027-03-01", true)]
    public void OneNoticeADay(string? last, bool due) => Assert.Equal(due, DailyNotice.Due(new(2026, 12, 27), last == null ? null : DateOnly.Parse(last)));

    [Fact]
    public void TheNoticeComesWithTheNewPicks() => Sta.Run(() =>
    {
        using var desk = new Desk(desk =>
        {
            desk.Library.SaveChoices(Choices.Default with { Notify = true, NewDayAt = new(18, 0) });
            desk.Library.AddDay(Desk.Day(26));
            desk.Library.SaveNotice(new(2026, 12, 26));
        });
        var notices = new List<string>();
        desk.Form.ShowNotice = (_, text) => { notices.Add(text); return true; };
        desk.Go("2026-12-27T17:59:00");
        desk.Form.Tick();
        Assert.Empty(notices);
        desk.Go("2026-12-27T18:00:00");
        desk.Form.Tick();
        Assert.Empty(notices);
        desk.Library.AddDay(Desk.Day(27));
        desk.Form.Tick();
        desk.Form.Tick();
        Assert.Single(notices);
    });

    [Fact]
    public void TheTextNamesThePicksAndFits()
    {
        string text = DailyNotice.Text(Desk.Day());
        Assert.Contains("Song: Title by Artist", text);
        Assert.Contains("Artist: Someone", text);
        Assert.Contains("Album: Record by Band", text);
        Assert.Equal(255, DailyNotice.Text(Desk.Day(27, TempLibrary.Pick(title: new string('x', 400)))).Length);
    }

    [Fact]
    public void StartingWithWindowsIsWrittenAndRemoved()
    {
        string? entry = null;
        var startup = new Startup(() => entry, value => entry = value);
        Assert.True(startup.Set(true));
        Assert.EndsWith("\" --tray", entry);
        Assert.True(startup.IsOn);
        Assert.True(startup.Set(false));
        Assert.Null(entry);
        Assert.False(new Startup(() => null, _ => throw new UnauthorizedAccessException()).Set(true));
    }

    [Fact]
    public void StartingWithWindowsFollowsAMovedApp()
    {
        const string Old = "\"C:\\Old\\DailyFinds.exe\" --tray";
        string? entry = Old;
        var startup = new Startup(() => entry, value => entry = value);
        // Another copy's entry is left alone.
        startup.Set(false);
        startup.Repair(false);
        Assert.Equal(Old, entry);
        Assert.True(startup.Set(false, was: true));
        Assert.Null(entry);
        startup.Repair(true);
        Assert.Null(entry);
        entry = Old;
        startup.Repair(true);
        Assert.True(startup.IsOn);
    }

    [Fact]
    public void ClosingClosesWhenTheNoticeIsOff() => Sta.Run(() =>
    {
        using var desk = new Desk();
        Assert.True(desk.Form.Closes(CloseReason.UserClosing));
    });

    [Fact]
    public void TurningTheNoticeOnWaitsForTheNextPicks() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.Apply(Choices.Default with { Notify = false, StartWithWindows = true });
        Assert.NotNull(desk.RunEntry);
        Assert.Null(desk.Library.LastNotice);
        desk.Form.Apply(Choices.Default with { Notify = true });
        Assert.Null(desk.RunEntry);
        Assert.Equal(new DateOnly(2026, 12, 27), desk.Library.LastNotice);
    });

    [Theory]
    [InlineData("2026-12-27T08:00:00Z", 26)]
    [InlineData("2026-12-27T12:00:00Z", 27)]
    public void TurningTheNoticeOnInSetupWaitsForTheNextPicks(string now, int day)
    {
        using var saved = new TempLibrary();
        DailyNotice.Save(saved.Library, Choices.Default with { Notify = true, NewDayAt = new(9, 0) }, DateTimeOffset.Parse(now));
        Assert.True(saved.Library.HasChoices);
        Assert.True(saved.Library.Choices.Notify);
        Assert.Equal(new DateOnly(2026, 12, day), saved.Library.LastNotice);
    }

    [Fact]
    public void HidingSaysTheAppIsStillRunning() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var notices = new List<string>();
        desk.Form.ShowNotice = (title, text) => { notices.Add(title + ". " + text); return true; };
        desk.Form.HideToTray();
        desk.Form.HideToTray();
        string notice = Assert.Single(notices);
        Assert.Contains("still running", notice);
        Assert.Contains("Exit", notice);
        Assert.True(notice.Length <= 255);
    });

    [Fact]
    public void ANoticeThatFailedIsTriedAgain() => Sta.Run(() =>
    {
        using var desk = new Desk();
        int tries = 0;
        desk.Form.ShowNotice = (_, _) => { tries++; return false; };
        desk.Form.HideToTray();
        desk.Form.HideToTray();
        Assert.Equal(2, tries);
    });

    [Fact]
    public void ExitDoesNotPromiseAltF4() => Sta.Run(() =>
    {
        // With the notice on, Alt+F4 can leave the app running. Exit always closes the app.
        using var desk = new Desk();
        var exit = BaseTests.MenuItems(desk.Form.MainMenuStrip!.Items).Single(item => item.Text == "E&xit");
        Assert.True(string.IsNullOrEmpty(exit.ShortcutKeyDisplayString));
        Assert.Contains("Alt+F4", MainForm.KeyboardHelp);
    });
}
