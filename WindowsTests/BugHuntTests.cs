namespace DailyFinds;

public class BugHuntTests
{
    private static Desk Open(Action<Desk>? before = null)
    {
        var desk = new Desk(desk => { desk.Library.AddDay(Desk.Day()); before?.Invoke(desk); });
        _ = desk.Form.Today.List.Handle;
        return desk;
    }

    [Fact]
    public void WithNoPreviewEnterGoesOnToTheFullSong() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Preview = null;
        desk.Form.Preview().GetAwaiter().GetResult();
        Assert.Equal("No preview found. Press Enter again to search YouTube for the full song.", desk.Form.Status.Text);
        Assert.Empty(desk.Opened);
        desk.Form.Preview().GetAwaiter().GetResult();
        Assert.Contains("youtube.com", Assert.Single(desk.Opened).Host);
        Assert.Equal("Searching YouTube.", desk.Form.Status.Text);
        // Another pick is looked for first.
        desk.Form.Today.List.Items[1].Selected = true;
        desk.Form.Preview().GetAwaiter().GetResult();
        Assert.Single(desk.Opened);
        Assert.Contains("this artist's songs", desk.Form.Status.Text);
    });

    [Fact]
    public void TheFullSongOpensItsOwnPage() => Sta.Run(() =>
    {
        var linked = TempLibrary.Pick() with { Links = new Dictionary<string, string> { ["Deezer"] = "https://www.deezer.com/track/1" } };
        using var desk = new Desk(desk => desk.Library.AddDay(Desk.Day(27, linked)));
        _ = desk.Form.Today.List.Handle;
        desk.Form.OpenFull();
        Assert.Equal("https://www.deezer.com/track/1", Assert.Single(desk.Opened).AbsoluteUri);
        Assert.Equal("Opened in Deezer.", desk.Form.Status.Text);
        Assert.Contains("Ctrl+P", MainForm.KeyboardHelp);
    });

    [Fact]
    public void StoppingASearchClearsItsMessage() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Form.Status.Text = "Finding a preview...";
        desk.Form.HideToTray();
        Assert.Equal("", desk.Form.Status.Text);
    });

    [Fact]
    public void AProblemThatIsStillThereAfterNewSettingsIsSaid() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Form.Report("Too narrow.");
        desk.Form.Apply(Choices.Default);
        desk.Form.Report("Too narrow.");
        Assert.Equal("Too narrow.", desk.Form.Status.Text);
    });

    [Fact]
    public void TheSameFindStaysSelectedWhenOneIsAdded() => Sta.Run(() =>
    {
        Find Saved(string id) => new(TempLibrary.Pick(id: id, title: "Song " + id), new(2026, 12, 20), "");
        using var desk = Open(desk => desk.Library.SaveFinds([Saved("1"), Saved("2")]));
        desk.Form.Pages.SelectedTab = desk.Form.Finds;
        desk.Form.ShowFinds();
        var list = desk.Form.Finds.List;
        _ = list.Handle;
        list.Items[1].Selected = true;
        desk.Library.SaveFinds(desk.Library.Finds.Append(Saved("3")));
        desk.Form.ShowFinds();
        Assert.Equal("1", list.Selected!.Pick!.Id);
    });

    [Theory]
    [InlineData("Finds 27.12.2026", 2, "Finds 27.12.2026.csv", true)]
    [InlineData("Finds 27.12.2026", 1, "Finds 27.12.2026.txt", false)]
    [InlineData("a.CSV", 1, "a.CSV", true)]
    [InlineData("a.txt", 2, "a.txt", false)]
    public void ExportsAreWhatWasChosen(string name, int filter, string file, bool csv) => Assert.Equal((file, csv), MainForm.ExportTarget(name, filter));

    [Fact]
    public void TheNotificationOpensTodaysPicks() => Sta.Run(() =>
    {
        using var desk = Open(desk => desk.Library.SaveChoices(Choices.Default with { Notify = true }));
        desk.Form.ShowNotice = (_, _) => true;
        _ = desk.Form.Handle;
        desk.Form.Pages.SelectedTab = desk.Form.Finds;
        desk.Form.ShowNewest();
        Assert.Same(desk.Form.Finds, desk.Form.Pages.SelectedTab);
        desk.Form.Tick();
        desk.Form.ShowNewest();
        Assert.Same(desk.Form.Today, desk.Form.Pages.SelectedTab);
    });
}

public class SiteWindowTests
{
    [Fact]
    public void KnownPagesAreInTheMenusAndNamesInTheSearch() => Sta.Run(() =>
    {
        using var desk = new Desk(desk =>
        {
            desk.Library.AddDay(Desk.Day());
            desk.Library.SaveFinds([new(TempLibrary.Pick(artist: "周杰倫"), new(2026, 12, 27), "")]);
            desk.Library.SavePages(new("artist-1", ["Jay Chou"], [], default));
            desk.Library.SavePages(new("artist-s27", [], [new(SiteKind.Listen, "Melon", "https://www.melon.com/1"), new(SiteKind.Home, "own.example", "http://own.example/")], default));
        });
        _ = desk.Form.Today.List.Handle;
        var menu = new ToolStripMenuItem();
        desk.Form.FillPlatforms(menu);
        Assert.Equal(["Search YouTube", "Artist's page on Melon"], menu.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text));
        menu.DropDownItems[1].PerformClick();
        Assert.Equal("https://www.melon.com/1", desk.Opened[^1].AbsoluteUri);
        Assert.Equal("Opened the artist's page on Melon.", desk.Form.Status.Text);
        desk.Form.FillBuying();
        desk.Form.BuyMenu.Items[0].PerformClick();
        Assert.Equal("http://own.example/", desk.Opened[^1].AbsoluteUri);
        Assert.Equal("Opened the artist's own site.", desk.Form.Status.Text);
        desk.Form.Pages.SelectedTab = desk.Form.Finds;
        desk.Form.FindSearch.Text = "jay chou";
        Assert.NotNull(Assert.Single(desk.Form.Finds.List.Entries).Pick);
    });
}

public class PageTabsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PagesGoRoundInSettingsAndSetup(bool setup) => Sta.Run(() =>
    {
        using var dialog = new SettingsDialog(Choices.Default, GenreCatalogue.Load(), CountryCatalogue.Load(), setup);
        var tabs = dialog.Tabs;
        _ = tabs.Handle;
        tabs.SelectedIndex = tabs.TabCount - 1;
        Assert.Equal(setup ? "Sync" : "App", tabs.SelectedTab!.Text);
        Assert.True(tabs.GoRound(Keys.Right));
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.False(tabs.GoRound(Keys.Right));
        Assert.True(tabs.GoRound(Keys.Left));
        Assert.Equal(setup ? "Sync" : "App", tabs.SelectedTab!.Text);
        Assert.False(tabs.GoRound(Keys.Left));
        var down = typeof(TabControl).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        down.Invoke(tabs, [new KeyEventArgs(Keys.Control | Keys.Tab)]);
        Assert.Equal(0, tabs.SelectedIndex);
        down.Invoke(tabs, [new KeyEventArgs(Keys.Control | Keys.Shift | Keys.Tab)]);
        Assert.Equal(setup ? "Sync" : "App", tabs.SelectedTab!.Text);
    });
}

public class RegionTreeTests
{
    [Fact]
    public void RegionsAreUnderTheirCountry() => Sta.Run(() =>
    {
        var places = new CountryCatalogue([new("GB", "United Kingdom", "Europe", ["eng"], 9), new("GB-SCT", "Scotland", "Europe", ["gla"], 5, ["Scotland"]), new("US", "United States", "North America", ["eng"], 9), new("US-HI", "Hawaii", "Oceania", ["haw"], 5, ["Hawaii"])]);
        using var tree = TickTree.Of(places, false, new HashSet<string> { "GB" });
        Assert.Equal("United Kingdom", tree.Node("Scotland")!.Parent!.Text);
        Assert.Equal("Oceania", tree.Node("Hawaii")!.Parent!.Name);
        Assert.Equal(["GB"], tree.Chosen);
        Assert.True(tree.Find("scot"));
        Assert.Equal("Scotland", tree.Tree.SelectedNode!.Text);
    });
}

public class StillLookingTests
{
    [Fact]
    public void ALongSearchForAPreviewIsNotSilent() => Sta.Run(() =>
    {
        using var desk = new Desk(before => before.Library.AddDay(Desk.Day()));
        var said = new List<string>();
        desk.Form.Speak = said.Add;
        desk.Form.ShowToday();
        _ = desk.Form.Today.List.Handle;
        desk.Form.QuietFor = TimeSpan.FromMilliseconds(20);
        var answer = new TaskCompletionSource<PreviewHit?>();
        desk.Waiting = answer.Task;
        var playing = desk.Form.Preview();
        for (int turn = 0; turn < 1000 && said.Count == 0; turn++) { Thread.Sleep(5); Application.DoEvents(); }
        Assert.Equal(["Still looking for a preview."], said);
        // The button stops it, so it says so.
        Assert.StartsWith("Stop", desk.Form.Today.Play.Text.Replace("&", ""));
        answer.SetResult(null);
        for (int turn = 0; turn < 100 && !playing.IsCompleted; turn++) { Thread.Sleep(5); Application.DoEvents(); }
        Assert.StartsWith("No preview found.", desk.Form.Status.Text);
        Assert.StartsWith("Play", desk.Form.Today.Play.Text.Replace("&", ""));
    });
}
