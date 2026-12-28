using System.Runtime.CompilerServices;

namespace DailyFinds;

public class BaseTests
{
    internal static string Root([CallerFilePath] string path = "") =>
        Directory.Exists(Path.GetDirectoryName(path)) ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..")) : FindRoot();

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Directory.Build.props"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Source folder not found.");
    }

    internal static IEnumerable<ToolStripMenuItem> MenuItems(ToolStripItemCollection items) =>
        items.OfType<ToolStripMenuItem>().SelectMany(item => MenuItems(item.DropDownItems).Prepend(item));

    [Fact]
    public void UpdatesNeverComeFromStreamSift()
    {
        string root = Root();
        var files = new[] { "Core", "Windows" }.SelectMany(folder =>
            Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs*", SearchOption.AllDirectories)).ToArray();
        Assert.NotEmpty(files);
        Assert.All(files, file =>
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("OnjLouis", text);
        });
    }

    [Fact]
    public void MainFormHasNoFunctionKeyShortcuts() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var form = desk.Form;
        var items = MenuItems(form.MainMenuStrip!.Items).ToArray();
        Assert.NotEmpty(items);
        Assert.All(items, item => Assert.False((item.ShortcutKeys & Keys.KeyCode) is >= Keys.F1 and <= Keys.F24, item.Text));
    });

    [Fact]
    public void AboutCreditsAndre() => Assert.Contains("Andre Louis", AppInfo.About);
}
