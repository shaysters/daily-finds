using System.Diagnostics;

namespace DailyFinds;

public class ClosingTests
{
    [Fact]
    public void ClosingAsksOnceItIsAChoice() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.Apply(Choices.Default with { Notify = true });
        // Some test computers have no notification area, and then the app always closes.
        if (!desk.Form.HasTray) return;
        desk.Form.AskClosing = () => null;
        Assert.Null(desk.Form.Closes(CloseReason.UserClosing));
        desk.Form.AskClosing = () => (OnClose.Quit, false);
        Assert.True(desk.Form.Closes(CloseReason.UserClosing));
        Assert.Equal(OnClose.Ask, desk.Library.Choices.Closing);
        desk.Form.AskClosing = () => (OnClose.KeepRunning, true);
        Assert.False(desk.Form.Closes(CloseReason.UserClosing));
        desk.Form.AskClosing = () => throw new InvalidOperationException("Asked again");
        Assert.False(desk.Form.Closes(CloseReason.UserClosing));
        Assert.True(desk.Form.Closes(CloseReason.WindowsShutDown));
        Assert.True(desk.Form.Closes(CloseReason.TaskManagerClosing));
    });

    [Fact]
    public void ClosingCanBeChangedInSettings() => Sta.Run(() =>
    {
        using var desk = new Desk();
        using var dialog = new SettingsDialog(Choices.Default, Desk.Genres, new([new("GH", "Ghana", "Africa", ["aka"], 670)]), false);
        Assert.True(dialog.ClosingButtons[OnClose.Ask].Checked);
        dialog.ClosingButtons[OnClose.Quit].Checked = true;
        Assert.True(dialog.TryAccept());
        Assert.Equal(OnClose.Quit, dialog.Result.Closing);
    });

    /// <summary>A browser that was opened from the app stays open after it, and must not keep the app's folder in use.</summary>
    [Fact]
    public void ProgramsOpenedFromTheAppLeaveItsFolderAlone()
    {
        string before = Directory.GetCurrentDirectory(), folder = Directory.CreateTempSubdirectory("DailyFindsTest").FullName;
        Process? opened = null;
        try
        {
            Directory.SetCurrentDirectory(folder);
            Program.LeaveFolder();
            opened = Process.Start(new ProcessStartInfo("cmd.exe", "/c pause") { CreateNoWindow = true, RedirectStandardInput = true })!;
            Directory.Delete(folder);
            Assert.False(opened.HasExited);
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            opened?.Kill();
            opened?.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }
}
