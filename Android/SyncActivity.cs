namespace DailyFinds;

/// <summary>Every way to keep devices the same. Any of them can be on at once.</summary>
[Activity(ConfigurationChanges = Kept)]
public sealed class SyncActivity : Screen
{
    private readonly Handler main = new(Looper.MainLooper!);
    private readonly Dictionary<SyncWay, (TextView Line, Button Button)> clouds = [];
    private SyncPage page = null!;
    private LinearLayout devices = null!;
    private Button now = null!;
    private string[] shown = [];
    private bool busy;

    /// <param name="connect">What was ticked in setup, to be connected at once.</param>
    internal static void Open(Screen from, IReadOnlyList<SyncWay> connect) =>
        from.StartActivity(new Intent(from, typeof(SyncActivity)).PutExtra("connect", connect.Select(way => (int)way).ToArray()));

    protected override void Build()
    {
        Title = SyncPage.Title;
        page = new(App.Syncing, TimeProvider.System);
        var column = Scroll(Body);
        column.AddView(Text(SyncPage.AboutOnPhone));
        column.AddView(Heading(SyncPage.WifiTitle));
        column.AddView(Text("Both devices are on the same Wi-Fi, with Daily Finds open. No account is needed."));
        column.AddView(Button(Plain(SyncPage.ShowHere), () => _ = Do(ShowNumber)));
        column.AddView(Button(Plain(SyncPage.TypeHere), () => _ = Do(TypeNumber)));
        column.AddView(Text(Plain(SyncPage.DevicesTitle)));
        column.AddView(devices = Column());
        foreach (var way in page.HasGoogle ? new[] { SyncWay.Google, SyncWay.Dropbox } : [SyncWay.Dropbox])
        {
            column.AddView(Heading(SyncPage.CloudTitle(way)));
            column.AddView(Text(SyncPage.CloudNote(way)));
            var line = Text("");
            var button = Button("", () => _ = Do(() => Change(way)));
            column.AddView(line);
            column.AddView(button);
            clouds[way] = (line, button);
        }
        column.AddView(Heading("All of them"));
        column.AddView(now = Button(Plain(SyncPage.SyncAtOnce), () => _ = Do(async () =>
        {
            Say(SyncPage.SyncingNow);
            Say(await page.SyncNow());
        })));
        App.Syncing.Told += Told;
        Fill();
        // Only the first time, not when Android makes this screen again.
        if (!Again && Intent!.GetIntArrayExtra("connect") is { Length: > 0 } ways) _ = Do(() => Connect([.. ways.Select(way => (SyncWay)way)]));
    }

    protected override void OnDestroy()
    {
        if (Shown) App.Syncing.Told -= Told;
        // New picks waited for this, because another device may have them.
        if (IsFinishing && Shown && App.Connecting) { App.Connecting = false; _ = App.Keeper.Work(); }
        base.OnDestroy();
    }

    private void Told() => main.Post(() => { if (!IsDestroyed) Fill(); });

    private void Fill()
    {
        var rows = page.Devices;
        string[] texts = [.. rows.Select(row => row.Text)];
        if (devices.ChildCount == 0 || !texts.SequenceEqual(shown))
        {
            shown = texts;
            devices.RemoveAllViews();
            if (rows.Count == 0) devices.AddView(Text(SyncPage.NoDevice));
            foreach (var (peer, text) in rows)
            {
                devices.AddView(Text(text));
                devices.AddView(Button("Disconnect " + peer.Name, () => _ = Do(() => Forget(peer))));
            }
        }
        foreach (var (way, (line, button)) in clouds)
        {
            if (page.Line(way) is var text && line.Text != text) line.Text = text;
            if (Plain(page.Button(way)) is var name && button.Text != name) button.Text = name;
        }
        now.Enabled = page.CanSync;
    }

    /// <summary>One thing at a time. What goes wrong is said, and closes nothing.</summary>
    private async Task Do(Func<Task> work)
    {
        if (busy) { Say(SyncPage.Busy); return; }
        busy = true;
        try { await work(); }
        catch (Exception error) { if (!IsDestroyed) Say(Syncing.Explain(error)); }
        finally { busy = false; }
        if (!IsDestroyed) Fill();
    }

    /// <summary>Goes on with what was ticked in setup, one after the other.</summary>
    private async Task Connect(IReadOnlyList<SyncWay> ways)
    {
        foreach (var way in clouds.Keys.Where(way => ways.Contains(way) && !page.Connected(way)).ToList()) { await Change(way); if (IsDestroyed) return; }
        if (ways.Contains(SyncWay.Wifi)) Say((Line + " " + SyncPage.WifiNext).Trim());
    }

    private Task<bool> Ask(string text)
    {
        var answer = new TaskCompletionSource<bool>();
        var box = Box(SyncPage.Title, text).SetPositiveButton("Disconnect", (_, _) => answer.TrySetResult(true))!.SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        box.DismissEvent += (_, _) => answer.TrySetResult(false);
        box.Show();
        return answer.Task;
    }

    private async Task Forget(SyncPeer peer)
    {
        if (!await Ask(SyncPage.AskForget(peer))) return;
        Say(SyncPage.Disconnecting);
        Say(await page.Forget(peer));
    }

    private async Task Change(SyncWay way)
    {
        if (!page.Connected(way)) { if (await (way == SyncWay.Google ? Google() : Dropbox())) Say(SyncPage.Joined(way)); return; }
        if (!await Ask(SyncPage.AskStop(way))) return;
        Say(SyncPage.Disconnecting);
        Say(await page.Stop(way));
    }

    // ---- The boxes that connect ----

    private async Task ShowNumber()
    {
        var box = new SyncBox(this, SyncPage.ConnectTitle, SyncPage.NumberHow, SyncPage.NumberName, null);
        SyncPeer? peer = null;
        box.First = async c =>
        {
            peer = await SyncPage.ShowNumber(App.Syncing, (number, said) =>
            {
                box.Text = number;
                box.Say(said ?? $"{SyncPage.NumberName}: {number}");
            }, c);
            return peer != null;
        };
        if (await box.Show()) Say(SyncPage.Joined(peer!));
    }

    private async Task TypeNumber()
    {
        var box = new SyncBox(this, SyncPage.ConnectTitle, SyncPage.TypeHow, SyncPage.TypeName, SyncPage.Connect) { Digits = true };
        SyncPeer? peer = null;
        box.Work = async c => peer = await SyncPage.TypeNumber(App.Syncing, box.Text, c);
        if (await box.Show()) Say(SyncPage.Joined(peer!));
    }

    private Task<bool> Dropbox()
    {
        var box = new SyncBox(this, SyncPage.DropboxTitle, SyncPage.DropboxHow, SyncPage.CodeName, SyncPage.Connect);
        box.Page = (Plain(SyncPage.OpenDropbox), () => box.Say(Browse(App.Syncing.Dropbox.SignIn()) ? SyncPage.DropboxOpens : SyncPage.NoBrowser));
        box.Work = c => App.Syncing.ConnectDropbox(box.Text, c);
        return box.Show();
    }

    private Task<bool> Google()
    {
        var box = new SyncBox(this, SyncPage.GoogleTitle, SyncPage.GoogleHow, null, Plain(SyncPage.OpenGoogle)) { Starting = SyncPage.GoogleOpens };
        Uri? opened = null;
        void Show(Uri address) { if (!Browse(address)) throw new GoogleException(SyncPage.NoBrowser); }
        // The same page once more, when the first got lost.
        box.Again = () => { if (opened != null) Show(opened); };
        box.Work = async c =>
        {
            try { await App.Syncing.ConnectGoogle(address => { opened = address; Show(address); }, c); }
            finally { opened = null; }
        };
        return box.Show();
    }
}

/// <summary>A box that stays open while it connects, and says what went wrong.</summary>
internal sealed class SyncBox(Screen screen, string title, string how, string? field, string? go)
{
    private readonly CancellationTokenSource stop = new();
    private TextView? status, number;
    private EditText? entry;
    private AlertDialog? dialog;
    private bool busy, done;
    private string text = "";

    /// <summary>What the main button does.</summary>
    internal Func<CancellationToken, Task> Work { get; set; } = _ => Task.CompletedTask;
    /// <summary>Used instead while that is busy.</summary>
    internal Action? Again { get; set; }
    /// <summary>What happens as soon as the box is there. True closes it.</summary>
    internal Func<CancellationToken, Task<bool>>? First { get; set; }
    internal (string Text, Action Run)? Page { get; set; }
    internal string Starting { get; set; } = SyncPage.Connecting;
    internal bool Digits { get; set; }

    internal string Text { get => entry?.Text ?? text; set { text = value; if (number != null) number.Text = value; } }

    internal void Say(string text)
    {
        if (status == null) return;
        // The same text again would not be said.
        status.Text = status.Text == text ? text + "\u00A0" : text;
    }

    /// <returns>True when it is connected.</returns>
    internal Task<bool> Show()
    {
        var answer = new TaskCompletionSource<bool>();
        var column = screen.Column();
        column.SetPadding(screen.Dp(8), screen.Dp(8), screen.Dp(8), 0);
        column.AddView(screen.Text(how));
        if (Page is { } page) column.AddView(screen.Button(page.Text, page.Run));
        if (field != null)
        {
            var label = screen.Text(field + ":");
            column.AddView(label);
            if (go == null)
            {
                column.AddView(number = screen.Heading(text));
                number.SetTextSize(Android.Util.ComplexUnitType.Sp, 28);
            }
            else
            {
                entry = new EditText(screen) { Id = View.GenerateViewId(), Hint = field };
                entry.InputType = Digits ? Android.Text.InputTypes.ClassNumber : Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
                entry.SetFilters([new Android.Text.InputFilterLengthFilter(500)]);
                label.LabelFor = entry.Id;
                column.AddView(entry);
            }
        }
        column.AddView(status = screen.Text(""));
        status.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        var scroll = new ScrollView(screen);
        scroll.AddView(column);
        var box = screen.Box(title).SetView(scroll)!.SetNegativeButton("Cancel", (_, _) => { })!;
        if (go != null) box.SetPositiveButton(go, (_, _) => { });
        dialog = box.Create()!;
        // A touch beside it would lose a number that is showing.
        dialog.SetCanceledOnTouchOutside(false);
        dialog.DismissEvent += (_, _) => { stop.Cancel(); status = null; answer.TrySetResult(done); };
        dialog.Show();
        // Given after it is shown, so that the button does not close the box.
        dialog.GetButton((int)DialogButtonType.Positive)?.SetOnClickListener(new Tap(() => _ = Try()));
        if (First != null) _ = Begin(First);
        return answer.Task;
    }

    private async Task Begin(Func<CancellationToken, Task<bool>> first) { if (await first(stop.Token)) Finish(); }

    private async Task Try()
    {
        if (busy)
        {
            try { Again?.Invoke(); } catch (GoogleException error) { Say(error.Message); }
            return;
        }
        busy = true;
        Say(Starting);
        try { await Work(stop.Token); Finish(); }
        catch (Exception error) { if (!stop.IsCancellationRequested) Say(Syncing.Explain(error)); }
        finally { busy = false; }
    }

    private void Finish()
    {
        if (stop.IsCancellationRequested) return;
        done = true;
        dialog?.Dismiss();
    }
}

/// <summary>Google sends the browser back here, by a kind of address that only this app has.</summary>
[Activity(Exported = true, NoHistory = true, Theme = "@android:style/Theme.NoDisplay")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = Scheme, DataPath = "/signed-in")]
public sealed class GoogleActivity : Activity
{
    // What Google knows the Android app by. While it is not there yet, Google is not offered.
    private const string None = "none", Number = None;
    private const string Scheme = "com.googleusercontent.apps." + Number;
    internal static GoogleApp? App => Number == None ? null : GoogleApp.Of(Number + ".apps.googleusercontent.com");

    protected override void OnCreate(Bundle? saved)
    {
        base.OnCreate(saved);
        if (MainApp.Ready.IsCompletedSuccessfully && Intent?.DataString is { } text && Uri.TryCreate(text, UriKind.Absolute, out var address)) MainApp.Ready.Result.Syncing.Google.Returned(address);
        // The app comes back as it was, with the box that waits for this.
        StartActivity(PackageManager!.GetLaunchIntentForPackage(PackageName!)!);
        Finish();
    }
}
