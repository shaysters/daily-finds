namespace DailyFinds;

/// <summary>Every way to keep devices the same. Any of them can be on at once.</summary>
internal sealed class SyncDialog : AppearanceForm
{
    private readonly Syncing syncing;
    private readonly TimeProvider time;
    private bool busy, loading;

    internal TextBox About { get; } = new() { AccessibleName = Words.Of("About syncing"), ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None, Width = 600, Height = 124, Text = AboutText };
    internal ListBox Devices { get; } = new() { AccessibleName = Words.Of("Connected devices"), Width = 580, Height = 80, IntegralHeight = false };
    internal TextBox DropboxLine { get; } = new() { AccessibleName = Words.Of("Dropbox"), ReadOnly = true, BorderStyle = BorderStyle.None, Width = 580 };
    internal TextBox GoogleLine { get; } = new() { AccessibleName = Words.Of("Google"), ReadOnly = true, BorderStyle = BorderStyle.None, Width = 580 };
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
    internal Button ShowHere { get; }
    internal Button TypeHere { get; }
    internal Button Forget { get; }
    internal Button Cloud { get; }
    internal Button Google { get; }
    internal Button Now { get; }

    // Tests answer these.
    internal Func<string, bool> Ask;
    internal Func<SyncPeer?> ShowNumber, TypeNumber;
    internal Func<bool> ConnectDropbox, ConnectGoogle;

    internal static string AboutText => Words.Of("Keep your finds, your Never again list, your picks, your listening streak and your music choices the same on all your devices. Turn on one way, or more than one at the same time. After that, syncing happens by itself while Daily Finds is running: when it opens, after each change, when you come back to its window, and every five minutes. Picks that were already shown never change.");

    private sealed record Row(SyncPeer Peer, string Text) { public override string ToString() => Text; }

    /// <param name="connect">What was ticked in setup, to be connected at once.</param>
    internal SyncDialog(Syncing syncing, Action<Uri> open, TimeProvider time, IReadOnlyList<SyncWay>? connect = null)
    {
        (this.syncing, this.time) = (syncing, time);
        Text = Words.Of("Sync with other devices");
        ClientSize = new(660, 520);
        MinimumSize = new(500, 400);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Ask = text => MessageBox.Show(this, text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        ShowNumber = () => { using var dialog = new ShowNumberDialog(syncing); return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Connected : null; };
        TypeNumber = () => { using var dialog = new TypeNumberDialog(syncing); return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Connected : null; };
        ConnectDropbox = () => { using var dialog = new DropboxDialog(syncing, open); return dialog.ShowDialog(this) == DialogResult.OK; };
        ConnectGoogle = () => { using var dialog = new GoogleDialog(syncing, open); return dialog.ShowDialog(this) == DialogResult.OK; };
        ShowHere = Ui.Button(Words.Of("Sho&w a number here..."), () => Connected(ShowNumber()));
        TypeHere = Ui.Button(Words.Of("&Type a number from another device..."), () => Connected(TypeNumber()));
        Forget = Ui.Button(Words.Of("Disconnect de&vice..."), () => _ = Do(ForgetSelected));
        Cloud = Ui.Button("", () => _ = Do(ChangeDropbox));
        Google = Ui.Button("", () => _ = Do(ChangeGoogle));
        Now = Ui.Button(Words.Of("&Sync now"), () => _ = Do(SyncNow));
        var close = new Button { Text = Words.Of("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;
        Devices.SelectedIndexChanged += (_, _) => { if (!loading) Forget.Enabled = Devices.SelectedItem is Row; };
        List<Control> ways = [About,
            Ui.Group(Words.Of("Same Wi-Fi"), Ui.Label(Words.Of("Both devices are on the same Wi-Fi, with Daily Finds open. No account is needed. Windows may ask whether Daily Finds may use the network. Choose Allow, or the other device cannot find this one.")),
                Ui.Row(ShowHere, TypeHere), Ui.Label(Words.Of("Connected &devices:")), Devices, Forget),
            Ui.Group(Words.Of("Your Dropbox"), Ui.Label(Words.Of("The devices do not have to be on at the same time. Daily Finds only sees its own folder in your Dropbox.")), DropboxLine, Cloud)];
        // Copies that others build themselves cannot sign in at Google, but what is connected can always be stopped.
        if (syncing.Google.Available || syncing.Google.Connected)
            ways.Add(Ui.Group(Words.Of("Your Google account"), Ui.Label(Words.Of("The devices do not have to be on at the same time. Daily Finds only sees its own hidden folder in your Google Drive, and none of your files.")), GoogleLine, Google));
        var body = Ui.Column([.. ways]);
        Controls.Add(Ui.Stack(body, body, Status, Ui.Row(Now, close)));
        syncing.Told += Told;
        Reload();
        if (connect?.Count > 0) Shown += (_, _) => BeginInvoke(() => _ = Do(() => Connect(connect)));
    }

    private async Task Connect(IReadOnlyList<SyncWay> ways)
    {
        if (ways.Contains(SyncWay.Google) && !syncing.Google.Connected) await ChangeGoogle();
        if (ways.Contains(SyncWay.Dropbox) && !syncing.Dropbox.Connected) await ChangeDropbox();
        if (IsDisposed || !ways.Contains(SyncWay.Wifi)) return;
        ShowHere.Focus();
        Say((Status.Text + " " + Words.Of("For the same Wi-Fi, open this window on both devices. Choose Show a number here on one, and Type a number from another device on the other.")).Trim());
    }

    private void Told() { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(Reload); } catch (InvalidOperationException) { } }

    internal void Reload()
    {
        if (IsDisposed) return;
        object[] rows = [.. syncing.Peers.Select(peer => new Row(peer, syncing.Met(peer.Id) is { } at ? Words.Of("{name}, synced at {time}", peer.Name, At(at)) : Words.Of("{name}, not met since Daily Finds was opened", peer.Name)))];
        if (rows.Length == 0) rows = [Words.Of("No device is connected yet.")];
        // The same rows again would only make a screen reader repeat them.
        if (!rows.Select(row => row.ToString()).SequenceEqual(Devices.Items.Cast<object>().Select(row => row.ToString())))
        {
            int keep = Math.Clamp(Devices.SelectedIndex, 0, rows.Length - 1);
            loading = true;
            Devices.Items.Clear();
            Devices.Items.AddRange(rows);
            Devices.SelectedIndex = keep;
            loading = false;
        }
        bool any = Devices.SelectedItem is Row;
        // A button that cannot be used any more would send the focus somewhere else.
        if (!any && Forget.Focused) Devices.Focus();
        Forget.Enabled = any;
        Show(DropboxLine, Cloud, syncing.Dropbox.Connected, syncing.DropboxProblem, syncing.DropboxAt, Words.Of("Connect Dropbo&x..."), Words.Of("Disconnect Dropbo&x..."));
        Show(GoogleLine, Google, syncing.Google.Connected, syncing.GoogleProblem, syncing.GoogleAt, Words.Of("Connect &Google..."), Words.Of("Disconnect &Google..."));
        Now.Enabled = syncing.Any;
    }

    private void Show(TextBox line, Button button, bool on, string? problem, DateTimeOffset? synced, string connect, string disconnect)
    {
        string text = !on ? Words.Of("Not connected.") : problem ?? (synced is { } at ? Words.Of("Connected, synced at {time}.", At(at)) : Words.Of("Connected."));
        if (line.Text != text) line.Text = text;
        string name = on ? disconnect : connect;
        if (button.Text != name) button.Text = name;
    }

    private string At(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).ToString("t");

    internal void Say(string text) => Ui.Say(Status, text);

    private void Connected(SyncPeer? peer)
    {
        Reload();
        if (peer != null) Say(Words.Of("Connected with {name}, and synced.", peer.Name));
    }

    /// <summary>One thing at a time, and never an error box from something that ran in the background.</summary>
    private async Task Do(Func<Task> work)
    {
        if (busy) { Say(Words.Of("Still busy. One moment.")); return; }
        busy = true;
        try { await work(); }
        catch (Exception error) { if (!IsDisposed) Say(Syncing.Explain(error)); }
        finally { busy = false; }
        if (!IsDisposed) Reload();
    }

    internal async Task ForgetSelected()
    {
        if (Devices.SelectedItem is not Row { Peer: var peer }) return;
        if (!Ask(Words.Of("Stop syncing with {name}? Everything stays on both devices.", peer.Name))) return;
        Say(Words.Of("Disconnecting."));
        await syncing.Forget(peer.Id, default);
        if (IsDisposed) return;
        Reload();
        Say(Words.Of("{name} is disconnected.", peer.Name));
    }

    internal async Task ChangeDropbox()
    {
        if (!syncing.Dropbox.Connected) { if (ConnectDropbox()) Say(Words.Of("Dropbox is connected, and synced.")); return; }
        if (!Ask(Words.Of("Stop syncing with Dropbox on this device? Everything stays on this device, and the copy in your Dropbox stays there for your other devices."))) return;
        Say(Words.Of("Disconnecting."));
        await syncing.DisconnectDropbox(default);
        if (!IsDisposed) Say(Words.Of("Dropbox is disconnected."));
    }

    internal async Task ChangeGoogle()
    {
        if (!syncing.Google.Connected) { if (ConnectGoogle()) Say(Words.Of("Google is connected, and synced.")); return; }
        if (!Ask(Words.Of("Stop syncing with Google on this device? Everything stays on this device, and the copy in your Google Drive stays there for your other devices."))) return;
        Say(Words.Of("Disconnecting."));
        await syncing.DisconnectGoogle(default);
        if (!IsDisposed) Say(Words.Of("Google is disconnected."));
    }

    internal async Task SyncNow()
    {
        Say(Words.Of("Syncing."));
        var start = time.GetUtcNow();
        await syncing.Now(true);
        if (IsDisposed) return;
        var said = new List<string>();
        foreach (var peer in syncing.Peers)
            said.Add(syncing.Met(peer.Id) >= start ? Words.Of("Synced with {name}.", peer.Name) : syncing.WifiProblem ?? Words.Of("{name} was not found. Open Daily Finds on it, on the same Wi-Fi.", peer.Name));
        if (syncing.Dropbox.Connected) said.Add(syncing.DropboxProblem ?? Words.Of("Synced with Dropbox."));
        if (syncing.Google.Connected) said.Add(syncing.GoogleProblem ?? Words.Of("Synced with Google."));
        Say(string.Join(" ", said.Distinct()));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) syncing.Told -= Told;
        base.Dispose(disposing);
    }
}

/// <summary>Shows a number until it is typed on the other device.</summary>
internal sealed class ShowNumberDialog : AppearanceForm
{
    private const int MostWrong = 5;
    private readonly Syncing syncing;
    private readonly CancellationTokenSource stop = new();
    internal TextBox Number { get; } = new() { AccessibleName = Words.Of("Number to type on the other device"), ReadOnly = true, TextAlign = HorizontalAlignment.Center };
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
    internal SyncPeer? Connected { get; private set; }

    internal ShowNumberDialog(Syncing syncing)
    {
        this.syncing = syncing;
        Text = Words.Of("Connect another device");
        ClientSize = new(660, 240);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Number.Font = new(Font.FontFamily, 24);
        var cancel = new Button { Text = Words.Of("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        string how = Words.Of("On the other device, open Sync with other devices, choose Type a number from another device, and type this number. This window closes by itself when it worked.");
        AccessibleDescription = how;
        Controls.Add(Ui.Stack(Number, Ui.Label(how), Number, Status, Ui.Row(cancel)));
        FormClosed += (_, _) => stop.Cancel();
        Shown += (_, _) => { Number.Focus(); _ = Wait(); };
    }

    internal async Task Wait()
    {
        for (int wrong = 0; ; wrong++)
        {
            string number = SyncLink.NewNumber();
            // With spaces a screen reader says each digit.
            Number.Text = string.Join(' ', number.ToCharArray());
            if (wrong > 0) Ui.Say(Status, Words.Of("That did not work. The new number is {number}.", Number.Text));
            try
            {
                Connected = await syncing.Wifi.Show(number, stop.Token);
                if (!IsDisposed) DialogResult = DialogResult.OK;
                return;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                if (IsDisposed) return;
                // Not a wrong number, or someone who keeps on trying.
                if (error is not (SyncRefusedException or EndOfStreamException or TimeoutException) || wrong + 1 >= MostWrong)
                {
                    Number.Text = "";
                    Ui.Say(Status, (error is SyncRefusedException ? Words.Of("Too many wrong numbers.") : Syncing.Explain(error)) + " " + Words.Of("Close this window and try again."));
                    return;
                }
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { stop.Cancel(); Number.Font.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>A window that stays open while it connects, and says what went wrong.</summary>
internal abstract class ConnectDialog : ChoiceDialog
{
    private readonly CancellationTokenSource stop = new();
    private bool busy;
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
    protected abstract TextBox Box { get; }
    protected virtual string Starting => Words.Of("Connecting. This can take a few seconds.");

    protected ConnectDialog(string title, Size size) : base(title, size)
    {
        Ok.Text = Words.Of("Connect");
        FormClosed += (_, _) => stop.Cancel();
    }

    protected override bool Accept() { _ = Try(); return false; }

    protected abstract Task Connect(CancellationToken c);

    internal async Task Try()
    {
        // Enter must not start it a second time. A disabled button would send the focus to Cancel.
        if (busy) return;
        busy = true;
        Ui.Say(Status, Starting);
        try
        {
            await Connect(stop.Token);
            if (!IsDisposed) DialogResult = DialogResult.OK;
        }
        catch (Exception error)
        {
            if (IsDisposed || stop.IsCancellationRequested) return;
            busy = false;
            Ui.Say(Status, Syncing.Explain(error));
            Box.Focus();
            Box.SelectAll();
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) stop.Cancel(); base.Dispose(disposing); }
}

internal sealed class TypeNumberDialog : ConnectDialog
{
    private readonly Syncing syncing;
    internal TextBox Number { get; } = new() { AccessibleName = Words.Of("Number from the other device"), MaxLength = 20 };
    protected override TextBox Box => Number;
    internal SyncPeer? Connected { get; private set; }

    internal TypeNumberDialog(Syncing syncing) : base(Words.Of("Connect another device"), new(660, 240))
    {
        this.syncing = syncing;
        string how = Words.Of("On the other device, open Sync with other devices and choose Show a number here. Then type that number. Your music choices become those of the devices that already sync, or of the one that shows the number.");
        AccessibleDescription = how;
        Fill(Ui.Stack(Number, Ui.Label(how), Ui.Label(Words.Of("&Number, 6 digits:")), Number, Status));
        Shown += (_, _) => Number.Focus();
    }

    protected override async Task Connect(CancellationToken c) =>
        Connected = await syncing.Wifi.Join(SyncLink.Number(Number.Text) ?? throw new SyncNotFoundException(Words.Of("The number has 6 digits.")), c);
}

internal sealed class DropboxDialog : ConnectDialog
{
    private readonly Syncing syncing;
    internal TextBox Code { get; } = new() { AccessibleName = Words.Of("Code from Dropbox"), MaxLength = 500, Width = 520 };
    internal Button Open { get; }
    protected override TextBox Box => Code;

    internal DropboxDialog(Syncing syncing, Action<Uri> open) : base(Words.Of("Connect Dropbox"), new(580, 330))
    {
        this.syncing = syncing;
        string how = string.Join("\n", Words.Of("1. Choose Open Dropbox. Your browser opens, and you may have to sign in."), Words.Of("2. Choose Allow. Dropbox then shows a code."), Words.Of("3. Copy the code, come back here, and paste it."), Words.Of("4. Choose Connect."));
        AccessibleDescription = how;
        Open = Ui.Button(Words.Of("&Open Dropbox"), () =>
        {
            try { open(syncing.Dropbox.SignIn()); Ui.Say(Status, Words.Of("Dropbox opens in your browser.")); Code.Focus(); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { Ui.Say(Status, Words.Of("Your browser could not be opened.")); }
        });
        Fill(Ui.Column(Ui.Label(how), Open, Ui.Label(Words.Of("&Code from Dropbox:")), Code, Status));
        Status.Width = 520;
        Shown += (_, _) => Open.Focus();
    }

    protected override Task Connect(CancellationToken c) => syncing.ConnectDropbox(Code.Text, c);
}

/// <summary>Signs in at Google in the browser. The answer comes back by itself, so nothing has to be copied.</summary>
internal sealed class GoogleDialog : ConnectDialog
{
    private readonly Syncing syncing;
    private readonly Action<Uri> open;
    private Uri? page;
    protected override TextBox Box => Status;
    protected override string Starting => Words.Of("Google opens in your browser. Come back here when you are done there. To open the page again, choose Open Google.");

    internal GoogleDialog(Syncing syncing, Action<Uri> open) : base(Words.Of("Connect Google"), new(580, 300))
    {
        (this.syncing, this.open) = (syncing, open);
        Ok.Text = Words.Of("&Open Google");
        string how = string.Join("\n", Words.Of("1. Choose Open Google. Your browser opens, and you may have to sign in."), Words.Of("2. Choose your account there, and let Daily Finds use its own folder."), Words.Of("3. Come back here. This window closes by itself when it worked."));
        AccessibleDescription = how;
        Status.Width = 520;
        Status.Multiline = true;
        Status.Height = 60;
        Fill(Ui.Column(Ui.Label(how), Status));
        Shown += (_, _) => Ok.Focus();
    }

    protected override bool Accept() { Again(); return false; }

    /// <summary>Opens the page, or the same one again when the first got lost.</summary>
    internal void Again()
    {
        if (page == null) { _ = Try(); return; }
        try { Show(page); } catch (GoogleException error) { Ui.Say(Status, error.Message); }
    }

    private void Show(Uri page)
    {
        try { open(page); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new GoogleException(Words.Of("Your browser could not be opened."), error); }
    }

    protected override async Task Connect(CancellationToken c)
    {
        try { await syncing.ConnectGoogle(address => { page = address; Show(address); }, c); }
        finally { page = null; }
    }
}
