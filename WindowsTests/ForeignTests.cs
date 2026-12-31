using System.Globalization;
using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>The language is one for the whole program, so these never run beside other tests.</summary>
[CollectionDefinition("Foreign", DisableParallelization = true)]
public class ForeignCollection;

[Collection("Foreign")]
public class ForeignTests
{
    private static string Source()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Core", "Language.cs"))) folder = Path.GetDirectoryName(folder)!;
        return folder;
    }

    /// <summary>A pretend language where every sentence of the app is there, between signs.</summary>
    private static Language Pretend()
    {
        var lines = new List<string> { "Language: polski", "Code: pl", "Translator: Kewin Wysocki" };
        foreach (string file in new[] { "Core", "Windows" }.SelectMany(folder => Directory.GetFiles(Path.Combine(Source(), folder), "*.cs")))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), """Words\.Of\("((?:[^"\\]|\\.)*)"|Words\.Count\("((?:[^"\\]|\\.)*)",\s*"((?:[^"\\]|\\.)*)"|Make\("((?:[^"\\]|\\.)*)"""))
            {
                string text = string.Concat(match.Groups[1].Value, match.Groups[3].Value, match.Groups[4].Value).Replace("\\\"", "\"");
                if (match.Groups[2].Success) lines.AddRange(["EN one: " + match.Groups[2].Value, "EN: " + text, $"PL one: ‹{text}›", $"PL few: ‹{text}›", $"PL many: ‹{text}›"]);
                else if (text != "") lines.AddRange(["EN: " + text, $"PL: ‹{text}›"]);
            }
        }
        foreach (string place in new[] { "Rock", "Brazilian", "Jazz", "Folk", "Africa", "Germany" }) lines.AddRange(["EN: " + place, $"PL: ‹{place}›"]);
        return Language.Read(string.Join('\n', lines));
    }

    private static void InPretend(Action test) => Sta.Run(() =>
    {
        var (culture, ui, all, allUi) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture);
        var pretend = Pretend();
        Assert.Empty(pretend.Problems);
        Words.Use(pretend);
        try { test(); }
        finally
        {
            Words.Use(Language.English);
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture, CultureInfo.DefaultThreadCurrentCulture, CultureInfo.DefaultThreadCurrentUICulture) = (culture, ui, all, allUi);
        }
    });

    private static readonly HashSet<string> Names = [AppInfo.Name, .. Platforms.Names, "Ghana", "dream pop", "samba", "jazz", "polka", "English", "polski", "Pick"];

    private static void Check(string where, string? text, List<string> left)
    {
        if (text == null || text.Contains('‹') || Names.Contains(text) || !Regex.IsMatch(text, "[A-Za-z]{3}")) return;
        // Days and times come from the computer.
        if (CultureInfo.CurrentCulture.DateTimeFormat.DayNames.Contains(text)) return;
        left.Add($"{where}: {text}");
    }

    private static List<string> Left(Control window)
    {
        var left = new List<string>();
        Look(window);
        return left;

        void Look(Control control)
        {
            string where = control.GetType().Name;
            Check(where, control.Text, left);
            Check(where + " name", control.AccessibleName, left);
            if (control is ButtonBase && control.Text == "" && control.Visible) left.Add(where + " has no name");
            Check(where + " description", control.AccessibleDescription, left);
            if (control is ListView list) foreach (ListViewItem row in list.Items) Check("row", row.Text, left);
            if (control is ListBox box) foreach (object row in box.Items) Check("row", row.ToString(), left);
            if (control is ComboBox combo) foreach (object row in combo.Items) Check("choice", row.ToString(), left);
            if (control is TreeView tree) foreach (TreeNode node in tree.Nodes) { Check("node", node.Text, left); foreach (TreeNode child in node.Nodes) Check("node", child.Text, left); }
            if (control is MenuStrip menu) foreach (ToolStripMenuItem item in menu.Items) Items(item);
            if (control.ContextMenuStrip is { } own) foreach (var item in own.Items.OfType<ToolStripMenuItem>()) Items(item);
            foreach (Control child in control.Controls) Look(child);
        }

        void Items(ToolStripMenuItem item)
        {
            Check("menu", item.Text, left);
            foreach (var child in item.DropDownItems.OfType<ToolStripMenuItem>()) Items(child);
        }
    }

    [Fact]
    public void EveryWindowIsInTheChosenLanguage() => InPretend(() =>
    {
        using var desk = new Desk(desk => desk.Library.AddDay(Desk.Day()));
        var pick = TempLibrary.Pick(id: "s27");
        using var settings = new SettingsDialog(Choices.Default, Desk.Genres, new([new("GH", "Ghana", "Africa", ["aka"], 670)]), false, () => { }, [Language.English, Pretend()]);
        using var setup = new SettingsDialog(Choices.Default, Desk.Genres, new([new("GH", "Ghana", "Africa", ["aka"], 670)]), true);
        using var start = new StartDialog("‹", desk.Form);
        using var never = new NeverAgainDialog(pick);
        using var blocked = new BlockedDialog(desk.Library);
        using var note = new NoteDialog("‹", "");
        using var edit = new NoteDialog("‹", "‹");
        using var send = new SendDialog("‹", "", "");
        using var text = new TextDialog("‹", "‹");
        using var device = new SyncWindowTests.Device("‹", SyncWindowTests.Port(), codes: new("https://codes.example/"));
        using var sync = new SyncDialog(device.Syncing, _ => { }, TimeProvider.System);
        using var shows = new ShowNumberDialog(device.Syncing);
        using var types = new TypeNumberDialog(device.Syncing);
        using var showsCode = new ShowCodeDialog(new SyncPage(device.Syncing, TimeProvider.System), _ => { });
        using var typesCode = new TypeCodeDialog(device.Syncing);
        using var dropbox = new DropboxDialog(device.Syncing, _ => { });
        using var google = new GoogleDialog(device.Syncing, _ => { });
        var left = new Form[] { sync, shows, types, showsCode, typesCode, dropbox, google, desk.Form, settings, setup, start, never, blocked, note, edit, send, text }.SelectMany(window => Left(window).Select(row => $"{window.GetType().Name}, {row}")).Distinct().ToList();
        Assert.True(left.Count == 0, string.Join('\n', left));
        Assert.DoesNotContain(MainForm.KeyboardHelp.Split('\n'), line => !line.Contains('‹'));
        Assert.Contains("‹Translated into polski by Kewin Wysocki.›", AppInfo.About);
    });

    [Fact]
    public void WhyAndWhereAreInTheChosenLanguage() => InPretend(() =>
    {
        Assert.Equal("‹From Ghana.›", Reasons.Show("From Ghana."));
        Assert.Equal("‹Local music from ‹Germany›, with few known listeners.› ‹No genre is listed.›", Reasons.Show("Local music from Germany, with few known listeners. No genre is listed."));
        Assert.Equal("‹One of the best-known songs by A. B. C, going by listeners on Deezer.›", Reasons.Show("One of the best-known songs by A. B. C, going by listeners on Deezer."));
        Assert.Equal("Something from an older version.", Reasons.Show("Something from an older version."));
        Assert.Contains("grudnia", new DateOnly(2026, 12, 29).ToString("D"));
    });

    [Fact]
    public async Task EveryReasonThatIsStoredIsKnown()
    {
        // Each sentence that Core keeps with a pick must have its translation in Reasons.
        string reasons = await File.ReadAllTextAsync(Path.Combine(Source(), "Core", "Reasons.cs"));
        string picker = await File.ReadAllTextAsync(Path.Combine(Source(), "Core", "Picker.cs"));
        foreach (Match match in Regex.Matches(picker, "\\$?\"((?:A (?:local|US|surprise)|Local music|Nothing fit your|Titled|Found through|First released|No genre is)[^\"]*)\""))
            if (!Regex.IsMatch(picker[..match.Index], @"Words\.Of\($"))
                Assert.Contains(Regex.Replace(match.Groups[1].Value, @"\{[^}]*\}.*", ""), reasons);
    }
}
