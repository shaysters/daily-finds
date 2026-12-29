using Onj.SignedUpdater;

namespace DailyFinds;

/// <summary>Stands in for the download page and for replacing files.</summary>
internal sealed class FakeUpdates : IUpdates
{
    public bool Available { get; set; } = true;
    internal UpdateOffer? Offer;
    internal Exception? Trouble;
    internal int Checks, Downloads;
    internal TaskCompletionSource? Wait;
    internal readonly List<(string Version, Reopen Reopen)> Started = [];

    internal static UpdateOffer New(string version, string notes = "## New\n- **Better** picks") => GitHubUpdates.Select([new GitHubRelease { Tag = "v" + version, Notes = notes, Assets =
        [.. new[] { "", ".json", ".json.sig" }.Select(end => new GitHubAsset { Name = $"a-{version}.zip{end}", Size = 1, Url = "https://github.com/a" })] }], "v", "a-{version}.zip", new(0, 0, 1));

    public Task<UpdateOffer?> Check(CancellationToken c) { Checks++; return Trouble != null ? Task.FromException<UpdateOffer?>(Trouble) : Task.FromResult(Offer); }
    public async Task<StagedUpdate> Download(UpdateOffer offer, Action<int>? percent, CancellationToken c)
    {
        Downloads++;
        percent?.Invoke(50);
        if (Wait != null) await Wait.Task.WaitAsync(c);
        return Trouble != null ? throw Trouble : new("folder", offer.Version);
    }
    public void Start(StagedUpdate staged, Reopen reopen) => Started.Add((staged.Version.ToString(3), reopen));
}

public class UpdateWindowTests
{
    private static Desk Published(string? version = "0.2.0", Choices? choices = null)
    {
        var desk = new Desk(desk => { desk.Updates.Offer = version == null ? null : FakeUpdates.New(version); if (choices != null) desk.Library.SaveChoices(choices); });
        desk.Form.CanOffer = desk.Form.OnScreen = () => true;
        desk.Form.OfferUpdate = _ => throw new InvalidOperationException("Unexpected window");
        return desk;
    }

    private static readonly Choices Alone = Choices.Default with { InstallUpdates = true };

    [Fact]
    public void CheckingSaysWhenThereIsNothingNew() => Sta.Run(() =>
    {
        using var desk = Published(null);
        BaseTests.MenuItems(desk.Form.MainMenuStrip!.Items).Single(item => item.Text == "&Check for updates...").PerformClick();
        Assert.Equal($"You have the newest version, {AppInfo.Version}.", desk.Form.Status.Text);
    });

    [Fact]
    public void BeforePublishingCheckingSaysSo() => Sta.Run(() =>
    {
        using var desk = Published();
        desk.Updates.Available = false;
        desk.Form.CheckForUpdates(MainForm.Asked.ByUser).Wait();
        Assert.Equal("Updates will work once Daily Finds has been published.", desk.Form.Status.Text);
        Assert.Equal(0, desk.Updates.Checks);
    });

    [Fact]
    public void AcceptingClosesTheAppAndStartsTheUpdate() => Sta.Run(() =>
    {
        using var desk = Published();
        _ = desk.Form.Handle;
        desk.Form.OfferUpdate = offer => new("folder", offer.Version);
        bool closed = false;
        desk.Form.FormClosed += (_, _) => closed = true;
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        Assert.Equal(("0.2.0", Reopen.Normal), Assert.Single(desk.Updates.Started));
        Assert.True(closed);
    });

    [Fact]
    public void ChoosingLaterIsNotAskedAgain() => Sta.Run(() =>
    {
        using var desk = Published();
        int offered = 0;
        desk.Form.OfferUpdate = _ => { offered++; return null; };
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        desk.Form.CheckForUpdates(MainForm.Asked.Daily).Wait();
        Assert.Equal(1, offered);
        Assert.Empty(desk.Updates.Started);
        desk.Form.CheckForUpdates(MainForm.Asked.ByUser).Wait();
        Assert.Equal(2, offered);
    });

    [Fact]
    public void ALaterFindDoesNotInterrupt() => Sta.Run(() =>
    {
        using var desk = Published();
        desk.Form.CheckForUpdates(MainForm.Asked.Daily).Wait();
        Assert.Equal("Version 0.2.0 is available. To get it, choose Check for updates in the Help menu.", desk.Form.Status.Text);
    });

    [Fact]
    public void AHiddenWindowGivesANotification() => Sta.Run(() =>
    {
        using var desk = Published();
        desk.Form.OnScreen = desk.Form.CanOffer = () => false;
        var notices = new List<string>();
        desk.Form.ShowNotice = (title, _) => { notices.Add(title); return true; };
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        desk.Form.CheckForUpdates(MainForm.Asked.Daily).Wait();
        Assert.Equal("Version 0.2.0 is available", Assert.Single(notices));
    });

    [Fact]
    public void TheSettingTurnsAutomaticChecksOff() => Sta.Run(() =>
    {
        using var desk = Published(choices: Choices.Default with { CheckUpdates = false });
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        desk.Form.CheckForUpdates(MainForm.Asked.Daily).Wait();
        Assert.Equal(0, desk.Updates.Checks);
        desk.Form.OfferUpdate = _ => null;
        desk.Form.CheckForUpdates(MainForm.Asked.ByUser).Wait();
        Assert.Equal(1, desk.Updates.Checks);
    });

    [Fact]
    public void InstallingWithoutAskingWaitsForTheWindowToClose() => Sta.Run(() =>
    {
        using var desk = Published(choices: Alone);
        _ = desk.Form.Handle;
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        desk.Form.Tick();
        Assert.Empty(desk.Updates.Started);
        Assert.Equal("Version 0.2.0 is ready. It will be installed after you close the window.", desk.Form.Status.Text);
        desk.Form.Close();
        Assert.Equal(("0.2.0", Reopen.No), Assert.Single(desk.Updates.Started));
    });

    [Fact]
    public void InTheNotificationAreaItInstallsAndComesBackHidden() => Sta.Run(() =>
    {
        using var desk = Published(choices: Alone with { Notify = true });
        _ = desk.Form.Handle;
        desk.Form.CheckForUpdates(MainForm.Asked.Daily).Wait();
        desk.Form.OnScreen = () => false;
        desk.Form.Tick();
        Assert.Equal(("0.2.0", Reopen.Hidden), Assert.Single(desk.Updates.Started));
    });

    [Fact]
    public void AutomaticTroubleStaysQuiet() => Sta.Run(() =>
    {
        using var desk = Published();
        desk.Updates.Trouble = new HttpRequestException("no");
        string before = desk.Form.Status.Text;
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        Assert.Equal(before, desk.Form.Status.Text);
        desk.Form.CheckForUpdates(MainForm.Asked.ByUser).Wait();
        Assert.Contains("could not be reached", desk.Form.Status.Text);
    });

    [Fact]
    public void TheResultIsToldAndAFailureIsNotRepeatedByItself() => Sta.Run(() =>
    {
        using var desk = Published(choices: Alone);
        var told = new List<string>();
        desk.Form.Tell = (_, text) => told.Add(text);
        desk.Form.TellUpdateResult(null);
        desk.Form.TellUpdateResult(new("0.2.0", null));
        Assert.Empty(told);
        Assert.Equal("Daily Finds has been updated to version 0.2.0.", desk.Form.Status.Text);
        desk.Form.TellUpdateResult(new("0.3.0", "One of its files was in use."));
        Assert.Contains("One of its files was in use.", Assert.Single(told));
        Assert.Contains(AppInfo.Version, told[0]);
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        Assert.Equal(0, desk.Updates.Downloads);
    });

    [Fact]
    public void TheWindowShowsWhatIsNewAndDownloads() => Sta.Run(() =>
    {
        var updates = new FakeUpdates { Wait = new() };
        using var dialog = new UpdateDialog(FakeUpdates.New("0.2.0"), updates);
        Assert.Equal("Version 0.2.0 is available", dialog.Text);
        Assert.Equal("New\r\n- Better picks", dialog.Notes.Text);
        Assert.True(dialog.Notes.ReadOnly);
        Assert.Equal("&Install and restart", dialog.Install.Text);
        var download = dialog.Download();
        Assert.Equal("Downloading, 50 percent.", dialog.Progress.Text);
        Assert.False(dialog.Install.Enabled);
        Assert.Equal("Stop download", dialog.Later.Text);
        updates.Wait.SetResult();
        Pump(download);
        Assert.Equal(new Version(0, 2, 0, 0), dialog.Staged!.Version);
    });

    [Fact]
    public void AFailedDownloadCanBeTriedAgain() => Sta.Run(() =>
    {
        var updates = new FakeUpdates { Trouble = new HttpRequestException("no") };
        using var dialog = new UpdateDialog(FakeUpdates.New("0.2.0"), updates);
        Pump(dialog.Download());
        Assert.Contains("could not be reached", dialog.Progress.Text);
        Assert.True(dialog.Install.Enabled);
        Assert.Equal("Later", dialog.Later.Text);
        Assert.Null(dialog.Staged);
    });

    private static void Pump(Task task)
    {
        for (int turn = 0; turn < 300 && !task.IsCompleted; turn++) { Application.DoEvents(); Thread.Sleep(10); }
        Assert.True(task.IsCompletedSuccessfully);
    }

    [Fact]
    public void TurningItOffStopsAWaitingUpdate() => Sta.Run(() =>
    {
        using var desk = Published(choices: Alone);
        _ = desk.Form.Handle;
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        desk.Form.Apply(Choices.Default);
        desk.Form.Close();
        Assert.Empty(desk.Updates.Started);
    });

    [Fact]
    public void TurningItOffDuringTheDownloadStopsItToo() => Sta.Run(() =>
    {
        using var desk = Published(choices: Alone);
        _ = desk.Form.Handle;
        desk.Updates.Wait = new();
        var check = desk.Form.CheckForUpdates(MainForm.Asked.AtStart);
        desk.Form.Apply(Choices.Default);
        desk.Updates.Wait.SetResult();
        Pump(check);
        desk.Form.Close();
        Assert.Empty(desk.Updates.Started);
    });

    [Fact]
    public void AMissedCheckIsTriedAgain() => Sta.Run(() =>
    {
        using var desk = Published();
        desk.Updates.Trouble = new HttpRequestException("no Wi-Fi yet");
        desk.Form.CheckForUpdates(MainForm.Asked.AtStart).Wait();
        desk.Updates.Trouble = null;
        for (int tick = 0; tick < 25; tick++) desk.Form.Tick();
        Assert.Equal(2, desk.Updates.Checks);
        Assert.StartsWith("Version 0.2.0 is available.", desk.Form.Status.Text);
    });

    [Fact]
    public void AnAnswerDoesNotOpenOverAnotherWindow() => Sta.Run(() =>
    {
        using var desk = Published();
        desk.Form.CanOffer = () => false;
        desk.Form.CheckForUpdates(MainForm.Asked.ByUser).Wait();
        Assert.StartsWith("Version 0.2.0 is available.", desk.Form.Status.Text);
    });

    [Fact]
    public void TheResultIsSpokenOnceTheWindowIsThere() => Sta.Run(() =>
    {
        using var desk = Published();
        var spoken = new List<string>();
        desk.Form.Speak = spoken.Add;
        desk.Form.OnScreen = () => false;
        desk.Form.TellUpdateResult(new("0.2.0", null));
        Assert.Empty(spoken);
        desk.Form.OnScreen = () => true;
        desk.Form.SayHeld();
        desk.Form.SayHeld();
        Assert.Equal("Daily Finds has been updated to version 0.2.0.", Assert.Single(spoken));
    });

    [Fact]
    public void WhatAnUpdateChangedIsShownOnce() => Sta.Run(() =>
    {
        using var desk = Published();
        var told = new List<string>();
        desk.Form.Tell = (title, text) => told.Add(title + ": " + text);
        desk.Form.News = "- A thing.";
        desk.Form.OnScreen = () => false;
        desk.Form.ShowNews();
        Assert.Empty(told);
        desk.Form.OnScreen = () => true;
        desk.Form.ShowNews();
        desk.Form.ShowNews();
        Assert.Equal("What's new: - A thing.", Assert.Single(told));
    });

    [Fact]
    public void ANewTimeZoneIsNoticed() => Sta.Run(() =>
    {
        using var desk = Published();
        var before = TimeZoneInfo.Local;
        desk.Form.Tick();
        Assert.NotSame(before, TimeZoneInfo.Local);
    });
}
