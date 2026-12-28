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
    public void TheQuestionIsNotAskedOverAPreview() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.Apply(Choices.Default with { Notify = true });
        if (!desk.Form.HasTray) return;
        _ = desk.Player.Play(new("https://example.com/a.mp3"), default);
        bool playing = true;
        desk.Form.AskClosing = () => { playing = desk.Player.Playing; return null; };
        desk.Form.Closes(CloseReason.UserClosing);
        Assert.False(playing);
    });

    [Fact]
    public void ASecondCloseWhileAskingAsksNothingMore() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.Apply(Choices.Default with { Notify = true });
        if (!desk.Form.HasTray) return;
        int asked = 0;
        desk.Form.AskClosing = () =>
        {
            if (++asked < 5) Assert.Null(desk.Form.Closes(CloseReason.UserClosing));
            return null;
        };
        desk.Form.Closes(CloseReason.UserClosing);
        desk.Form.Closes(CloseReason.UserClosing);
        Assert.Equal(2, asked);
    });

    /// <summary>Nobody can close a hidden window by hand. Something outside, such as taskkill, wants the app to end.</summary>
    [Fact]
    public void AHiddenAppThatIsToldToCloseEnds() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.ShowNotice = (_, _) => true;
        desk.Form.Apply(Choices.Default with { Notify = true, Closing = OnClose.KeepRunning });
        if (!desk.Form.HasTray) return;
        Assert.False(desk.Form.Closes(CloseReason.UserClosing));
        desk.Form.HideToTray();
        Assert.True(desk.Form.Closes(CloseReason.UserClosing));
    });

    [Fact]
    public void TheKeyHelpSaysThatClosingIsAChoice() => Assert.Contains("you choose whether the app keeps running", MainForm.KeyboardHelp);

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
