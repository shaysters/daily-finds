namespace DailyFinds;

public class MainFormTests
{
    private static Desk Open(Action<Desk>? more = null) => new(desk => { desk.Library.AddDay(Desk.Day()); more?.Invoke(desk); });
    private static string[] Lines(PickPage page) => [.. page.List.Entries.Select(entry => entry.Text)];

    private static void Select(PickPage page, int index)
    {
        foreach (ListViewItem item in page.List.Items) item.Selected = item.Index == index;
        page.ShowDetails();
    }

    [Fact]
    public void TodayReadsAsPromised() => Sta.Run(() =>
    {
        using var desk = Open();
        Assert.Equal(["Song: Title by Artist, 1991, dream pop", "Artist: Someone, dream pop, active since 1991", "Album: Record by Band, 1991, dream pop",
            "On this day: Old One by Old Band, 1991, dream pop"], Lines(desk.Form.Today));
        _ = desk.Form.Today.List.Handle;
        Select(desk.Form.Today, 0);
        Assert.Contains("From dream pop.", desk.Form.Today.Details.Text);
        Assert.Contains("About dream pop: Dreamy.", desk.Form.Today.Details.Text);
    });

    [Fact]
    public void NothingOffersToChangeAPick() => Sta.Run(() =>
    {
        using var desk = Open();
        var names = BaseTests.MenuItems(desk.Form.MainMenuStrip!.Items).Select(item => item.Text!).Concat(SettingsTests.Everything(desk.Form).OfType<Button>().Select(button => button.Text))
            .Concat(desk.Form.Today.List.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Select(item => item.Text!)).ToArray();
        Assert.True(names.Length > 20);
        Assert.All(names, name => Assert.DoesNotMatch("(?i)swap|skip|reroll|refresh|another|replace", name.Replace("&", "")));
    });

    [Fact]
    public void ShortcutsAreUnique() => Sta.Run(() =>
    {
        using var desk = Open();
        var keys = BaseTests.MenuItems(desk.Form.MainMenuStrip!.Items).Select(item => item.ShortcutKeys).Where(key => key != Keys.None).ToArray();
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Contains(Keys.Control | Keys.S, keys);
        Assert.Contains(Keys.Control | Keys.D1, keys);
    });

    [Fact]
    public void MidnightDoesNotDisturbReading() => Sta.Run(() =>
    {
        using var desk = Open();
        _ = desk.Form.Today.List.Handle;
        var before = Lines(desk.Form.Today);
        Select(desk.Form.Today, 1);
        desk.Library.AddDay(Desk.Day(28));
        desk.Go("2026-12-28T00:00:10");
        desk.Form.OnScreen = () => true;
        desk.Form.Tick();
        Assert.Equal(before, Lines(desk.Form.Today));
        Assert.Equal(1, desk.Form.Today.List.SelectedIndices[0]);
        Assert.Equal("New picks are ready. Press Ctrl+1 to see them.", desk.Form.Status.Text);
        desk.Form.GoToday();
        Assert.Equal("s28", desk.Form.Today.List.Entries.First().Pick!.Id);
        Assert.Equal("", desk.Form.Status.Text);
    });

    [Fact]
    public void EmptyRowsFillInWithoutMovingTheSelection() => Sta.Run(() =>
    {
        using var desk = new Desk(desk => desk.Library.AddDay(new(new(2026, 12, 27), false, [PickKind.Song, PickKind.Album], [TempLibrary.Pick()], null, false)));
        var page = desk.Form.Today;
        _ = page.List.Handle;
        Assert.Equal(["Song: Title by Artist, 1991, dream pop", "Album: still looking", "On this day: still looking"], Lines(page));
        Select(page, 1);
        var item = page.List.Items[1];
        desk.Form.Filled(desk.Library.FillDay(new(2026, 12, 27), [TempLibrary.Pick(PickKind.Album, "l", "Record", "Band")], null, true));
        Assert.Equal(["Song: Title by Artist, 1991, dream pop", "Album: Record by Band, 1991, dream pop", "On this day: no album found for this date"], Lines(page));
        Assert.Same(item, page.List.Items[1]);
        Assert.True(item.Selected);
        Assert.Contains("From dream pop", page.Details.Text);
        Assert.Contains("All of today's picks", desk.Form.Status.Text);
    });

    [Fact]
    public void AnEmptyRowExplainsItself() => Sta.Run(() =>
    {
        using var desk = new Desk();
        _ = desk.Form.Today.List.Handle;
        Assert.Equal("Song: still looking", Lines(desk.Form.Today)[0]);
        desk.Form.OpenDefault();
        Assert.Equal("This one has not been found yet.", desk.Form.Status.Text);
        Assert.Empty(desk.Opened);
    });

    [Fact]
    public void PreviewPlaysStopsAndCounts() => Sta.Run(() =>
    {
        using var desk = Open();
        _ = desk.Form.Today.List.Handle;
        desk.Form.Preview().GetAwaiter().GetResult();
        Assert.True(desk.Player.Playing);
        Assert.Equal(MainForm.StopText, desk.Form.Today.Play.Text);
        Assert.Equal([new DateOnly(2026, 12, 27)], desk.Library.ActiveDates);
        desk.Form.Preview().GetAwaiter().GetResult();
        Assert.False(desk.Player.Playing);
        Assert.Equal(MainForm.PlayText, desk.Form.Today.Play.Text);
        Assert.Single(desk.Player.Played);
    });

    [Fact]
    public void AMissingPreviewIsSaidAndDoesNotCount() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Preview = null;
        _ = desk.Form.Today.List.Handle;
        desk.Form.Preview().GetAwaiter().GetResult();
        Assert.StartsWith("No preview found.", desk.Form.Status.Text);
        Assert.Empty(desk.Library.ActiveDates);
    });

    [Fact]
    public void OnlyTodaysOwnPicksCountForTheStreak() => Sta.Run(() =>
    {
        using var desk = Open(desk => desk.Library.AddDay(Desk.Day(26)));
        _ = desk.Form.Today.List.Handle;
        Select(desk.Form.Today, 3);
        desk.Form.OpenDefault();
        Assert.Empty(desk.Library.ActiveDates);
        desk.Form.Pages.SelectedTab = desk.Form.History;
        desk.Form.ShowHistory();
        _ = desk.Form.History.List.Handle;
        Assert.Contains("26", Lines(desk.Form.History)[0]);
        Assert.DoesNotContain(desk.Form.History.List.Entries, entry => entry.Date.Day == 27);
        Select(desk.Form.History, 0);
        desk.Form.OpenDefault();
        Assert.Empty(desk.Library.ActiveDates);
        desk.Form.Pages.SelectedTab = desk.Form.Today;
        Select(desk.Form.Today, 0);
        desk.Form.OpenDefault();
        Assert.Single(desk.Library.ActiveDates);
        Assert.Equal(3, desk.Opened.Count);
    });

    [Fact]
    public void TheStreakCanBeHidden() => Sta.Run(() =>
    {
        using var desk = Open(desk => { desk.Library.MarkActive(new(2026, 12, 26)); desk.Library.MarkActive(new(2026, 12, 25)); });
        desk.Form.ShowHistory();
        Assert.Equal("Listening streak: 2 days. Best: 2.", desk.Form.StreakLine.Text);
        desk.Library.SaveChoices(Choices.Default with { ShowStreak = false });
        desk.Form.ShowHistory();
        Assert.Equal("", desk.Form.StreakLine.Text);
    });

    [Fact]
    public void FindsAreSavedSearchedEditedAndRemoved() => Sta.Run(() =>
    {
        using var desk = Open();
        _ = desk.Form.Today.List.Handle;
        desk.Form.AskNote = (_, _) => "for the car";
        desk.Form.SaveFind();
        Select(desk.Form.Today, 2);
        desk.Form.AskNote = (_, _) => null;
        desk.Form.SaveFind();
        Assert.Equal("for the car", Assert.Single(desk.Library.Finds).Note);
        desk.Form.AskNote = (_, _) => "";
        desk.Form.SaveFind();
        desk.Form.Pages.SelectedTab = desk.Form.Finds;
        desk.Form.ShowFinds();
        _ = desk.Form.Finds.List.Handle;
        Assert.Equal(2, desk.Form.Finds.List.Items.Count);
        desk.Form.FindSearch.Text = "the CAR";
        Assert.Equal("Song: Title by Artist, 1991, dream pop, note: for the car", Assert.Single(Lines(desk.Form.Finds)));
        desk.Form.FindSearch.Text = "";
        desk.Form.FindKind.SelectedIndex = 3;
        Assert.StartsWith("Album: Record", Assert.Single(Lines(desk.Form.Finds)));
        desk.Form.FindKind.SelectedIndex = 0;
        Select(desk.Form.Finds, 1);
        string? offered = null;
        desk.Form.AskNote = (_, note) => { offered = note; return "changed"; };
        desk.Form.SaveFind();
        Assert.Equal("for the car", offered);
        Assert.Equal(["changed", ""], desk.Library.Finds.Select(find => find.Note));
        desk.Form.Ask = _ => false;
        desk.Form.RemoveFind();
        Assert.Equal(2, desk.Library.Finds.Count);
        desk.Form.Ask = _ => true;
        desk.Form.RemoveFind();
        Assert.Single(desk.Library.Finds);
    });

    [Fact]
    public void NeverAgainLeavesTodayAlone() => Sta.Run(() =>
    {
        using var desk = Open();
        _ = desk.Form.Today.List.Handle;
        var before = Lines(desk.Form.Today);
        desk.Form.AskBlock = pick => new(BlockTarget.Song, pick.Id, "Title by Artist");
        desk.Form.NeverAgain();
        desk.Form.NeverAgain();
        Assert.Single(desk.Library.Blocks);
        desk.Form.ShowToday();
        Assert.Equal(before, Lines(desk.Form.Today));
        Assert.Contains("next new picks", desk.Form.Status.Text);
    });

    [Fact]
    public void EmptyListsSaySo() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Form.ShowHistory();
        Assert.Equal("Earlier days will be listed here.", Assert.Single(Lines(desk.Form.History)));
        desk.Form.Pages.SelectedTab = desk.Form.Finds;
        desk.Form.ShowFinds();
        Assert.StartsWith("Nothing is saved yet", Assert.Single(Lines(desk.Form.Finds)));
        _ = desk.Form.Finds.List.Handle;
        desk.Form.OpenDefault();
        Assert.Equal("Nothing is selected.", desk.Form.Status.Text);
    });

    [Fact]
    public void SharingCopiesText() => Sta.Run(() =>
    {
        using var desk = Open();
        _ = desk.Form.Today.List.Handle;
        desk.Form.Share();
        Assert.StartsWith("Song: Title by Artist (1991, dream pop)\r\nhttps://www.youtube.com/", desk.Copied);
    });

    [Fact]
    public void ADamagedFileIsExplained() => Sta.Run(() =>
    {
        using var saved = new TempLibrary();
        File.WriteAllText(Path.Combine(saved.Folder, "Finds.json"), "broken");
        saved.Reload();
        string text = MainForm.DamageText(saved.Library);
        Assert.Contains("Finds.json", text);
        Assert.Contains(saved.Folder, text);
        Assert.Contains("nothing new will be saved", text);
    });

    [Fact]
    public void EveryControlHasAName() => Sta.Run(() =>
    {
        using var desk = Open();
        Assert.All(SettingsTests.Everything(desk.Form).Where(control => control is ButtonBase or TextBoxBase or ListControl or TabControl or ListView),
            control => Assert.False(string.IsNullOrWhiteSpace(control.AccessibilityObject.Name), control.GetType().Name));
    });

    [Fact]
    public void ANewDayIsOnlyAnnouncedOnceItsPicksAreThere() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Form.OnScreen = () => true;
        desk.Go("2026-12-28T00:00:10");
        desk.Form.Tick();
        Assert.NotEqual(MainForm.NewDayText, desk.Form.Status.Text);
        var day = Desk.Day(28);
        desk.Library.AddDay(day);
        desk.Form.Filled(day);
        Assert.Equal(MainForm.NewDayText, desk.Form.Status.Text);
        desk.Form.Status.Text = "Reading";
        desk.Form.Tick();
        desk.Form.Filled(day);
        Assert.Equal("Reading", desk.Form.Status.Text);
    });

    [Fact]
    public void ANewDayIsAnnouncedEvenIfAPickCannotBeFound() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Form.OnScreen = () => true;
        desk.Go("2026-12-28T00:00:10");
        desk.Library.AddDay(new(new(2026, 12, 28), false, [PickKind.Song, PickKind.Album], [TempLibrary.Pick(id: "s28")], null, false));
        // Nothing is being searched for at this moment, so there is nothing to wait for.
        desk.Form.Tick();
        Assert.Equal(MainForm.NewDayText, desk.Form.Status.Text);
    });

    private static ToolStripMenuItem Buy(ToolStripItemCollection items) => Assert.Single(items.OfType<ToolStripMenuItem>(), item => item.Text == "Suppor&t the artist");

    [Fact]
    public void EveryPickCanBeBoughtFromEveryMenu() => Sta.Run(() =>
    {
        using var desk = Open();
        _ = desk.Form.Today.List.Handle;
        var pick = desk.Form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "&Pick");
        for (int row = 0; row < 4; row++)
        {
            Select(desk.Form.Today, row);
            desk.Form.FillBuying();
            Assert.Equal(7, Buy(desk.Form.Today.List.ContextMenuStrip!.Items).DropDownItems.Count);
            Assert.Equal(7, desk.Form.BuyMenu.Items.Count);
        }
        Assert.Equal(Keys.Control | Keys.U, pick.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Suppor&t the artist...").ShortcutKeys);
        Assert.Contains(SettingsTests.Everything(desk.Form.Today).OfType<Button>(), button => button.Text == "Suppor&t the artist...");
        Select(desk.Form.Today, 1);
        desk.Form.FillBuying();
        desk.Form.BuyMenu.Items[0].PerformClick();
        Assert.Equal("https://bandcamp.com/search?q=Someone&item_type=b", Assert.Single(desk.Opened).AbsoluteUri);
        Assert.Equal("Opened a search on Bandcamp. Nothing is bought until you pay there.", desk.Form.Status.Text);
    });

    [Fact]
    public void AnEmptyRowHasNothingToBuy() => Sta.Run(() =>
    {
        using var desk = new Desk(desk => desk.Library.AddDay(new(new(2026, 12, 27), false, [PickKind.Song], [], null, true)));
        _ = desk.Form.Today.List.Handle;
        Select(desk.Form.Today, 0);
        desk.Form.Buy();
        Assert.Equal("This one has not been found yet.", desk.Form.Status.Text);
        Assert.False(desk.Form.BuyMenu.Visible);
        Assert.Empty(desk.Opened);
    });
}
