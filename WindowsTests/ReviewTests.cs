using System.Reflection;
using System.Runtime.InteropServices;

namespace DailyFinds;

/// <summary>Faults found by the review, kept fixed.</summary>
public class ReviewTests
{
    /// <summary>Goes past the real keyboard, where someone may be holding Shift or Ctrl.</summary>
    private static bool Press(Control control, Keys key)
    {
        _ = control.Handle;
        var message = Message.Create(control.Handle, 0x0100, (nint)(int)key, 0);
        return (bool)typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(control, [message, key])!;
    }

    [Fact]
    public void EnterInTheSearchBoxSearches() => Sta.Run(() =>
    {
        using var dialog = new SettingsDialog(Choices.Default, GenreCatalogue.Load(), CountryCatalogue.Load(), true);
        foreach (var (tree, text) in new[] { (dialog.Genres, "samba"), (dialog.Countries, "Ghana") })
        {
            tree.Search.Text = text;
            Assert.True(Press(tree.Search, Keys.Enter));
            Assert.Equal(text, tree.Tree.SelectedNode!.Text);
        }
        Assert.Equal(DialogResult.None, dialog.DialogResult);
    });

    private static char? Letter(string text)
    {
        int at = text.Replace("&&", "").IndexOf('&');
        return at < 0 ? null : char.ToUpperInvariant(text.Replace("&&", "")[at + 1]);
    }

    private static void Unique(string where, IEnumerable<string> texts)
    {
        var twice = texts.Select(Letter).Where(letter => letter != null).GroupBy(letter => letter).Where(group => group.Count() > 1).Select(group => group.Key);
        Assert.True(!twice.Any(), $"{where}: {string.Join(", ", twice)}");
    }

    private static IEnumerable<string> Letters(Control root) => SettingsTests.Everything(root).Where(control => control is ButtonBase { UseMnemonic: true } or Label { UseMnemonic: true }).Select(control => control.Text);

    [Fact]
    public void NothingAsksForLikes() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var words = desk.Form.MainMenuStrip!.Items.Cast<ToolStripMenuItem>().SelectMany(menu => menu.DropDownItems.Cast<ToolStripItem>()).Select(item => item.Text!)
            .Concat(new[] { desk.Form.Today, desk.Form.Finds, desk.Form.History }.SelectMany(page => page.Controls.Cast<Control>().SelectMany(Inside)).Select(control => control.Text)).ToArray();
        Assert.Contains(words, text => text.Replace("&", "").StartsWith("Never again", StringComparison.Ordinal));
        Assert.DoesNotContain(words, text => text.Replace("&", "").Contains("like this", StringComparison.OrdinalIgnoreCase));

        static IEnumerable<Control> Inside(Control control) => control.Controls.Cast<Control>().SelectMany(Inside).Prepend(control);
    });

    [Fact]
    public void EveryAltLetterMeansOneThing() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var menus = desk.Form.MainMenuStrip!.Items.Cast<ToolStripItem>().Select(item => item.Text!).ToArray();
        foreach (var page in new[] { desk.Form.Today, desk.Form.Finds, desk.Form.History }) Unique(page.Text, menus.Concat(Letters(page)));
        using var dialog = new SettingsDialog(Choices.Default, GenreCatalogue.Load(), CountryCatalogue.Load(), false, () => { });
        foreach (TabPage page in dialog.Tabs.TabPages) Unique(page.Text, Letters(page));
        using var never = new NeverAgainDialog(TempLibrary.Pick());
        Unique(never.Text, Letters(never));
        using var send = new SendDialog("Title by Artist", "", "");
        Unique(send.Text, Letters(send));
        using var start = new StartDialog("Artist", desk.Form);
        Unique(start.Text, Letters(start));
    });

    [Fact]
    public void ADamagedDaysFileNeverOpensABoxByItself() => Sta.Run(() =>
    {
        var boxes = new List<string>();
        Saving.Failed = boxes.Add;
        try
        {
            using var desk = new Desk(desk =>
            {
                File.WriteAllText(Path.Combine(desk.Saved.Folder, "Days.json"), "broken");
                desk.Saved.Reload();
                desk.Library.SaveChoices(Choices.Default with { Notify = true });
                desk.Library.SavePrepared(new(new DayService(desk.Library, new Picker(desk.Music, Desk.Genres, new Random(1)), Desk.Genres, desk.Clock).Fingerprint(), Desk.Day()));
            });
            for (int time = 0; time < 5; time++) desk.Form.Tick();
            desk.Form.GoToday();
            Assert.Empty(boxes);
            Assert.Contains("saved", desk.Form.Status.Text);
        }
        finally { Saving.Failed = null; }
    });

    [Fact]
    public void AProblemIsSaidOnce() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.Report("Offline.");
        desk.Form.Status.Text = "Reading";
        desk.Form.Report("Offline.");
        Assert.Equal("Reading", desk.Form.Status.Text);
        desk.Form.Report(null);
        desk.Form.Report("Offline.");
        Assert.Equal("Offline.", desk.Form.Status.Text);
    });

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void StartingWithWindowsStaysOutOfTheWay(bool notify, bool startup, bool hidden) =>
        Assert.Equal(hidden, MainForm.StaysInTray(Choices.Default with { Notify = notify, StartWithWindows = startup }));
}
