namespace DailyFinds;

public class SettingsTests
{
    private static readonly GenreCatalogue Genres = GenreCatalogue.Load();
    private static readonly CountryCatalogue Countries = CountryCatalogue.Load();
    private static SettingsDialog Open(Choices? choices = null, bool first = false) => new(choices ?? Choices.Default, Genres, Countries, first) { OfferStartup = () => false };

    internal static IEnumerable<Control> Everything(Control root) => root.Controls.Cast<Control>().SelectMany(child => Everything(child).Prepend(child));

    private static void Same(Choices expected, Choices actual)
    {
        Assert.Equal(expected.Kinds, actual.Kinds);
        Assert.Equal(expected.Platforms, actual.Platforms);
        Assert.True(expected.Eras.SetEquals(actual.Eras));
        Assert.True(expected.GenreIds.SetEquals(actual.GenreIds));
        Assert.True(expected.SurpriseOn.SetEquals(actual.SurpriseOn));
        Assert.True(expected.CountryCodes.SetEquals(actual.CountryCodes));
        Assert.Equal(expected with { SurpriseOn = [], CountryCodes = [], Kinds = [], Platforms = [], Eras = [], GenreIds = [] }, actual with { SurpriseOn = [], CountryCodes = [], Kinds = [], Platforms = [], Eras = [], GenreIds = [] }, Compare);
    }

    private static bool Compare(Choices left, Choices right) => left.ToString() == right.ToString();

    [Fact]
    public void AcceptingSetupGivesTheDefaults() => Sta.Run(() =>
    {
        using var dialog = Open(first: true);
        Assert.NotNull(dialog.AcceptButton);
        Assert.True(dialog.TryAccept());
        Same(Choices.Default, dialog.Result);
    });

    [Fact]
    public void ChoicesComeBackAsTheyWere() => Sta.Run(() =>
    {
        var choices = Choices.Default with
        {
            Kinds = [PickKind.Album], AllGenres = false, GenreIds = [Genres.Find("samba")!.Id], Eras = [0, 1980], Popularity = Popularity.RadioHits, Lyrics = LyricsChoice.NonExplicitOnly,
            SurpriseOn = [DayOfWeek.Sunday, DayOfWeek.Wednesday], AllCountries = false, CountryCodes = ["GH", "IS"], LocalArtists = false, NativeLanguage = true, Platforms = ["Spotify", "Tidal"], DefaultPlatform = "Tidal", ShowStreak = false, Notify = true, NewDayAt = new(18, 30), CheckUpdates = false, Appearance = AppearanceMode.Dark
        };
        using var dialog = Open(choices);
        Assert.True(dialog.TryAccept());
        Same(choices, dialog.Result);
    });

    [Fact]
    public void EachThingNeedsAtLeastOneChoice() => Sta.Run(() =>
    {
        using var dialog = Open();
        foreach (var box in dialog.PlatformBoxes.Values) box.Checked = false;
        Assert.Contains("platform", dialog.Missing()!.Value.Text);
        foreach (var box in dialog.Eras.Values) box.Checked = false;
        Assert.Contains("era", dialog.Missing()!.Value.Text);
        foreach (TreeNode region in dialog.Countries.Tree.Nodes) region.Checked = false;
        Assert.Contains("country", dialog.Missing()!.Value.Text);
        foreach (TreeNode family in dialog.Genres.Tree.Nodes) family.Checked = false;
        Assert.Contains("genre", dialog.Missing()!.Value.Text);
        foreach (var box in dialog.Kinds.Values) box.Checked = false;
        Assert.Contains("song, artist or album", dialog.Missing()!.Value.Text);
        Assert.False(dialog.TryAccept());
    });

    [Fact]
    public void TickingAGenreTicksWhatIsBelowAndOneCanBeUnticked() => Sta.Run(() =>
    {
        using var dialog = Open(Choices.Default with { AllGenres = false, GenreIds = [] });
        var rock = dialog.Genres.Tree.Nodes["Rock"]!;
        rock.Checked = true;
        Assert.Equal(Genres.All.Count(genre => genre.Family == "Rock"), dialog.Genres.Chosen.Count());
        Assert.Contains("all of", rock.Text);
        dialog.Genres.Node("shoegaze")!.Checked = false;
        Assert.DoesNotContain(Genres.Find("shoegaze")!.Id, dialog.Genres.Chosen);
        Assert.True(dialog.Genres.Node("grunge")!.Checked);
        Assert.False(rock.Checked);
        Assert.False(dialog.Genres.All);
    });

    [Fact]
    public void EveryGenreIsInTheTreeOnce() => Sta.Run(() =>
    {
        using var dialog = Open();
        static int Count(TreeNodeCollection nodes) => nodes.Cast<TreeNode>().Sum(node => 1 + Count(node.Nodes));
        Assert.Equal(Genres.All.Count + Genres.Families.Count, Count(dialog.Genres.Tree.Nodes));
    });

    [Theory]
    [InlineData("dungeon synth", "dungeon synth")]
    [InlineData("Shoeg", "shoegaze")]
    [InlineData("forro", "forró")]
    public void GenreSearchMovesToTheGenre(string typed, string found) => Sta.Run(() =>
    {
        using var dialog = Open();
        Assert.True(dialog.Genres.Find(typed));
        Assert.Equal(found, dialog.Genres.Tree.SelectedNode!.Text);
        Assert.False(dialog.Genres.Find("zzzzzz"));
    });

    [Fact]
    public void CountriesCanBeFoundAndTicked() => Sta.Run(() =>
    {
        using var dialog = Open(Choices.Default with { AllCountries = false, CountryCodes = [] });
        Assert.True(dialog.Countries.Find("cote d"));
        Assert.True(dialog.Countries.Find("Ghana"));
        dialog.Countries.Tree.SelectedNode!.Checked = true;
        Assert.True(dialog.TryAccept());
        Assert.Equal(["GH"], dialog.Result.CountryCodes);
        Assert.False(dialog.Result.AllCountries);
    });

    [Fact]
    public void SettingsSayTodayStays() => Sta.Run(() =>
    {
        using var dialog = Open();
        Assert.Contains(Everything(dialog).OfType<TextBox>(), box => box.Text == "Changes start with your next new picks. Today's picks stay as they are.");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TurningOnNotificationsOffersStartingWithWindows(bool answer) => Sta.Run(() =>
    {
        using var dialog = Open();
        int asked = 0;
        dialog.OfferStartup = () => { asked++; return answer; };
        dialog.Notify.Checked = true;
        Assert.Equal((1, answer, true), (asked, dialog.StartWithWindows.Checked, dialog.Notify.Checked));
    });

    [Fact]
    public void LayoutPanelsAddNothingToWhatIsRead() => Sta.Run(() =>
    {
        using var desk = new Desk();
        using var dialog = Open();
        foreach (var root in new Form[] { dialog, desk.Form })
            Assert.All(Everything(root).Where(control => control is TableLayoutPanel or FlowLayoutPanel or UserControl), panel => Assert.True(string.IsNullOrEmpty(panel.AccessibilityObject.Name), panel.AccessibilityObject.Name));
    });

    [Fact]
    public void EveryControlHasAName() => Sta.Run(() =>
    {
        using var folder = new TempLibrary();
        folder.Library.SaveBlocks([new(BlockTarget.Genre, "x", "polka")]);
        foreach (Form form in new Form[] { Open(), new BlockedDialog(folder.Library), new NeverAgainDialog(TempLibrary.Pick()) })
            using (form)
                Assert.All(Everything(form).Where(control => control.TabStop && control is ButtonBase or TextBoxBase or ListControl or TreeView or TabControl or ListView),
                    control => Assert.False(string.IsNullOrWhiteSpace(control.AccessibilityObject.Name), $"{form.Text}: {control.GetType().Name}"));
    });

    [Fact]
    public void ABlockCanBeChangedAndRemoved() => Sta.Run(() =>
    {
        using var folder = new TempLibrary();
        folder.Library.SaveBlocks([new(BlockTarget.Song, "s", "Song by A"), new(BlockTarget.Genre, "g", "polka")]);
        using var dialog = new BlockedDialog(folder.Library);
        Assert.Equal(["Song: Song by A", "Genre: polka"], dialog.Rows.Items.Cast<object>().Select(row => row.ToString()));
        dialog.Rows.SelectedIndex = 1;
        dialog.Wider.Checked = true;
        dialog.ListedUnder.Checked = true;
        Assert.Equal(new Block(BlockTarget.Genre, "g", "polka", true, true), folder.Library.Blocks[1]);
        Assert.Contains("with subgenres", dialog.Rows.Items[1]!.ToString());
        Assert.Equal(1, dialog.Rows.SelectedIndex);
        dialog.RemoveSelected();
        Assert.Single(folder.Library.Blocks);
        dialog.RemoveSelected();
        Assert.Empty(folder.Library.Blocks);
        Assert.Equal("Nothing is here yet.", dialog.Rows.Items[0]);
        Assert.False(dialog.Remove.Enabled);
    });

    [Fact]
    public void NeverAgainStartsNarrow() => Sta.Run(() =>
    {
        using var dialog = new NeverAgainDialog(TempLibrary.Pick() with { ArtistName = "Simon & Garfunkel", ArtistIds = ["a", "b"], MainArtist = "Simon" });
        Assert.All(new[] { dialog.Collaborations, dialog.Subgenres, dialog.Listed }, box => Assert.False(box.Checked));
        Assert.Contains("Simon & Garfunkel", dialog.Item!.Text);
        Assert.False(dialog.Item.UseMnemonic);
        Assert.Equal(new Block(BlockTarget.Song, "1", "Title by Simon & Garfunkel"), dialog.Chosen());
        Assert.False(dialog.Collaborations.Enabled || dialog.Subgenres.Enabled || dialog.Listed.Enabled);
        dialog.Artist!.Checked = true;
        Assert.True(dialog.Collaborations.Enabled);
        Assert.False(dialog.Subgenres.Enabled);
        Assert.Equal(new Block(BlockTarget.Artist, "a", "Simon"), dialog.Chosen());
        dialog.Genre!.Checked = true;
        Assert.Equal(new Block(BlockTarget.Genre, "g1", "dream pop"), dialog.Chosen());
        dialog.Subgenres.Checked = dialog.Listed.Checked = true;
        Assert.Equal(new Block(BlockTarget.Genre, "g1", "dream pop", true, true), dialog.Chosen());
    });

    [Fact]
    public void NewPicksComeAtMidnightOrAtAChosenTime() => Sta.Run(() =>
    {
        using var dialog = Open(first: true);
        Assert.True(dialog.AtMidnight.Checked);
        Assert.False(dialog.NewDayAt.Enabled);
        Assert.Contains(dialog.AtTime, Everything(dialog.Tabs.TabPages[0]));
        dialog.AtTime.Checked = true;
        Assert.True(dialog.NewDayAt.Enabled);
        Assert.True(dialog.TryAccept());
        Assert.Equal(new TimeOnly(9, 0), dialog.Result.NewDayAt);
        dialog.AtMidnight.Checked = true;
        Assert.True(dialog.TryAccept());
        Assert.Equal(TimeOnly.MinValue, dialog.Result.NewDayAt);
        using var later = Open(Choices.Default with { NewDayAt = new(18, 30) });
        Assert.True(later.AtTime.Checked);
        Assert.Equal(37, later.NewDayAt.SelectedIndex);
    });

    [Fact]
    public void UpdatesAreCheckedForButNotInstalledAlone() => Sta.Run(() =>
    {
        using var dialog = Open(first: true);
        Assert.True(dialog.CheckUpdates.Checked);
        Assert.False(dialog.InstallUpdates.Checked);
        Assert.Contains(dialog.CheckUpdates, Everything(dialog.Tabs.TabPages[6]));
        dialog.InstallUpdates.Checked = true;
        Assert.True(dialog.TryAccept());
        Assert.True(dialog.Result.InstallUpdates);
        dialog.CheckUpdates.Checked = false;
        Assert.False(dialog.InstallUpdates.Enabled);
        Assert.True(dialog.TryAccept());
        Assert.False(dialog.Result.InstallUpdates);
    });
}
