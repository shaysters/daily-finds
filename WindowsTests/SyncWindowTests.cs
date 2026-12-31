using System.Net;

namespace DailyFinds;

public class SyncWindowTests
{
    private static int nextPort = 41_000 + Random.Shared.Next(5_000);

    private sealed class NoWeb : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c) => throw new HttpRequestException("offline");
    }

    /// <summary>A device that is only reachable inside this computer.</summary>
    internal sealed class Device : IDisposable
    {
        internal readonly TempLibrary Saved = new();
        internal readonly Syncing Syncing;
        internal Device(string name, int port, string? google = "secret", Uri? codes = null, HttpMessageHandler? web = null)
        {
            List<IPEndPoint> here = [new(IPAddress.Loopback, port), new(IPAddress.Loopback, port + 1)];
            Syncing = new(Saved.Library, new DayService(Saved.Library, null!, Desk.Genres, TimeProvider.System), new SyncVault(Saved.Folder, bytes => bytes, bytes => bytes),
                (work, _) => { lock (Saved) work(); return Task.CompletedTask; }, name, TimeProvider.System, new(IPAddress.Loopback, [port, port + 1], () => here, () => here), web ?? new NoWeb(), google == null ? null : GoogleApp.Desktop(google), codes: codes);
        }
        public void Dispose() { Syncing.Dispose(); Saved.Dispose(); }
    }

    internal static int Port() => Interlocked.Add(ref nextPort, 2);

    // The messages of the window are handled while waiting, as in the real app.
    private static void Wait(Task task)
    {
        var limit = DateTime.UtcNow.AddSeconds(25);
        while (!task.IsCompleted && DateTime.UtcNow < limit) { Application.DoEvents(); Thread.Sleep(10); }
        Assert.True(task.IsCompleted, "This took too long.");
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void TwoWindowsConnectWithTheNumberAndDisconnect() => Sta.Run(() =>
    {
        int port = Port();
        using var a = new Device("Computer", port);
        using var b = new Device("Phone", port);
        a.Saved.Library.SaveFinds([new(TempLibrary.Pick(), new(2026, 12, 29), "")]);
        using var shows = new ShowNumberDialog(a.Syncing);
        using var types = new TypeNumberDialog(b.Syncing);
        _ = (shows.Handle, types.Handle);
        var showing = shows.Wait();
        Assert.Matches(@"^\d( \d){5}$", shows.Number.Text);
        types.Number.Text = "12";
        Wait(types.Try());
        Assert.Contains("6 digits", types.Status.Text);
        types.Number.Text = shows.Number.Text;
        Wait(types.Try());
        Wait(showing);
        Assert.Equal("Phone", shows.Connected!.Name);
        Assert.Equal("Computer", types.Connected!.Name);
        Assert.Single(b.Saved.Library.Finds);

        using var window = new SyncDialog(b.Syncing, _ => { }, TimeProvider.System) { Ask = _ => true };
        Assert.StartsWith("Computer, synced at", window.Devices.Items[0].ToString());
        Wait(window.SyncNow());
        Assert.Contains("Synced with Computer.", window.Status.Text);
        Wait(window.ForgetSelected());
        Assert.False(b.Syncing.Any || window.Forget.Enabled || window.Now.Enabled);
        Assert.Contains("Computer is disconnected", window.Status.Text);
        Assert.Single(b.Saved.Library.Finds);
    });

    [Fact]
    public void AWrongNumberBringsANewOneAndTheNextWorks() => Sta.Run(() =>
    {
        int port = Port();
        using var a = new Device("A", port);
        using var b = new Device("B", port);
        using var shows = new ShowNumberDialog(a.Syncing);
        using var types = new TypeNumberDialog(b.Syncing);
        _ = (shows.Handle, types.Handle);
        var showing = shows.Wait();
        string first = shows.Number.Text;
        types.Number.Text = first[..^1] + (first[^1] == '1' ? '2' : '1');
        Wait(types.Try());
        Assert.Contains("not right", types.Status.Text);
        for (int turn = 0; shows.Number.Text == first && turn < 200; turn++) { Application.DoEvents(); Thread.Sleep(10); }
        Assert.Contains(shows.Number.Text, shows.Status.Text);
        types.Number.Text = shows.Number.Text;
        Wait(types.Try());
        Wait(showing);
        Assert.True(a.Syncing.Any && b.Syncing.Any);
    });

    [Fact]
    public void DropboxOpensItsPageAndExplainsWhenItCannotBeReached() => Sta.Run(() =>
    {
        using var a = new Device("A", Port());
        Uri? opened = null;
        using var dialog = new DropboxDialog(a.Syncing, page => opened = page);
        _ = dialog.Handle;
        dialog.Code.Text = "code";
        Wait(dialog.Try());
        Assert.Contains("Open Dropbox first", dialog.Status.Text);
        dialog.CreateControl();
        a.Syncing.Dropbox.SignIn();
        Wait(dialog.Try());
        Assert.Contains("internet connection", dialog.Status.Text);
        Assert.False(a.Syncing.Any);
        using var window = new SyncDialog(a.Syncing, _ => { }, TimeProvider.System) { ConnectDropbox = () => false };
        Assert.Equal("Not connected.", window.DropboxLine.Text);
        Assert.Equal("No device is connected yet.", window.Devices.Items[0].ToString());
        Assert.False(window.Now.Enabled);
        Assert.Null(opened);
    });

    [Fact]
    public void GoogleOpensItsPageOpensItAgainAndExplainsProblems() => Sta.Run(() =>
    {
        using var a = new Device("A", Port());
        var opened = new List<Uri>();
        using var dialog = new GoogleDialog(a.Syncing, opened.Add);
        _ = dialog.Handle;
        var trying = dialog.Try();
        Assert.Contains("browser", dialog.Status.Text);
        dialog.Again();
        Assert.Equal(2, opened.Count);
        Assert.Equal(opened[0], opened[1]);
        string Part(string name) => Uri.UnescapeDataString(opened[0].Query.Split(name + "=")[1].Split('&')[0]);
        using var browser = new HttpClient();
        Wait(browser.GetStringAsync($"{Part("redirect_uri")}/?state={Part("state")}&code=x"));
        Wait(trying);
        Assert.Contains("Google could not be reached", dialog.Status.Text);
        Assert.False(a.Syncing.Any);
        dialog.Again();
        Assert.Equal(3, opened.Count);
        Assert.NotEqual(opened[0], opened[2]);
    });

    [Fact]
    public void ThePrivacyPolicyOpensFromTheSyncWindow() => Sta.Run(() =>
    {
        using var a = new Device("A", Port());
        var opened = new List<Uri>();
        using var window = new SyncDialog(a.Syncing, opened.Add, TimeProvider.System);
        // A window that is not on the screen does not let its buttons be pressed in the normal way.
        static void Press(Button button) => typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(button, [EventArgs.Empty]);
        Press(window.Privacy);
        Assert.Equal(AppInfo.Privacy, Assert.Single(opened));
        Assert.Contains("Opened the privacy policy", window.Status.Text);
        using var without = new SyncDialog(a.Syncing, _ => throw new System.ComponentModel.Win32Exception(2), TimeProvider.System);
        Press(without.Privacy);
        Assert.Contains(AppInfo.Privacy.AbsoluteUri, without.Status.Text);
    });

    [Fact]
    public void ABrowserThatDoesNotOpenIsExplained() => Sta.Run(() =>
    {
        using var a = new Device("A", Port());
        using var dialog = new GoogleDialog(a.Syncing, _ => throw new System.ComponentModel.Win32Exception(2));
        _ = dialog.Handle;
        Wait(dialog.Try());
        Assert.Contains("browser could not be opened", dialog.Status.Text);
    });

    [Fact]
    public void GoogleIsOnlyShownWhereItWorks() => Sta.Run(() =>
    {
        using var a = new Device("A", Port());
        using var b = new Device("B", Port(), google: null);
        using var with = new SyncDialog(a.Syncing, _ => { }, TimeProvider.System) { ConnectGoogle = () => false };
        using var without = new SyncDialog(b.Syncing, _ => { }, TimeProvider.System);
        Assert.Equal("Not connected.", with.GoogleLine.Text);
        Assert.NotNull(with.Google.Parent);
        Assert.Null(without.Google.Parent);
        // Someone who is connected already can always stop it.
        var vault = new SyncVault(b.Saved.Folder, bytes => bytes, bytes => bytes);
        vault.Change(ways => ways with { Google = "r" });
        using var connected = new Syncing(b.Saved.Library, new DayService(b.Saved.Library, null!, Desk.Genres, TimeProvider.System), vault, (work, _) => { work(); return Task.CompletedTask; }, "B", TimeProvider.System, WifiPlaces.Here, new NoWeb());
        using var still = new SyncDialog(connected, _ => { }, TimeProvider.System);
        Assert.NotNull(still.Google.Parent);
    });
}
