namespace DailyFinds;

/// <summary>Every way to keep devices the same. Any of them can be on at once.</summary>
internal sealed class SyncDialog : AppearanceForm
{
    private readonly Syncing syncing;
    private readonly SyncPage page;
    private bool busy, loading;

    internal TextBox About { get; } = new() { AccessibleName = Words.Of("About syncing"), ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None, Width = 600, Height = 124, Text = SyncPage.About };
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
    internal Button Privacy { get; }
    internal TextBox CodeLine { get; } = new() { AccessibleName = Words.Of("Sync code"), ReadOnly = true, BorderStyle = BorderStyle.None, Width = 580 };
    internal Button CodeButton { get; }
    internal Button TypeCode { get; }
    internal Button NewCode { get; }
    internal Button StopCode { get; }

    // Tests answer these.
    internal Func<string, bool> Ask;
    /// <summary>For what cannot be undone. Enter alone does not do it.</summary>
    internal Func<string, bool> AskCarefully;
    internal Func<SyncPeer?> ShowNumber, TypeNumber;
    internal Func<bool> ConnectDropbox, ConnectGoogle, ConnectCode;
    internal Action ShowCode;

    private sealed record Row(SyncPeer Peer, string Text) { public override string ToString() => Text; }

    /// <param name="connect">What was ticked in setup, to be connected at once.</param>
    internal SyncDialog(Syncing syncing, Action<Uri> open, TimeProvider time, IReadOnlyList<SyncWay>? connect = null, Action<string>? copy = null)
    {
        (this.syncing, page) = (syncing, new(syncing, time));
        Text = SyncPage.Title;
        ClientSize = new(660, 520);
        MinimumSize = new(500, 400);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Ask = text => MessageBox.Show(this, text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        AskCarefully = text => MessageBox.Show(this, text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        ShowNumber = () => { using var dialog = new ShowNumberDialog(syncing); return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Connected : null; };
        TypeNumber = () => { using var dialog = new TypeNumberDialog(syncing); return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Connected : null; };
        ConnectDropbox = () => { using var dialog = new DropboxDialog(syncing, open); return dialog.ShowDialog(this) == DialogResult.OK; };
        ConnectGoogle = () => { using var dialog = new GoogleDialog(syncing, open); return dialog.ShowDialog(this) == DialogResult.OK; };
        ConnectCode = () => { using var dialog = new TypeCodeDialog(syncing); return dialog.ShowDialog(this) == DialogResult.OK; };
        ShowCode = () => { using var dialog = new ShowCodeDialog(page, copy ?? Clipboard.SetText); dialog.ShowDialog(this); };
        CodeButton = Ui.Button("", () => _ = Do(MakeOrShowCode));
        TypeCode = Ui.Button(SyncPage.TypeCodeHere, () => { if (busy) Say(SyncPage.Busy); else if (ConnectCode()) { Reload(); Say(page.JoinedCode); } });
        NewCode = Ui.Button(SyncPage.NewCode, () => _ = Do(ChangeCode));
        StopCode = Ui.Button(SyncPage.StopCode, () => _ = Do(DisconnectCode));
        ShowHere = Ui.Button(SyncPage.ShowHere, () => Connected(ShowNumber()));
        TypeHere = Ui.Button(SyncPage.TypeHere, () => Connected(TypeNumber()));
        Forget = Ui.Button(SyncPage.ForgetDevice, () => _ = Do(ForgetSelected));
        Cloud = Ui.Button("", () => _ = Do(() => Change(SyncWay.Dropbox)));
        Google = Ui.Button("", () => _ = Do(() => Change(SyncWay.Google)));
        Now = Ui.Button(SyncPage.SyncAtOnce, () => _ = Do(SyncNow));
        Privacy = Ui.Button(SyncPage.PrivacyButton, () => Say(SyncPage.ReadPrivacy(address =>
        {
            try { open(address); return true; }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
        })));
        var close = new Button { Text = Words.Of("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;
        Devices.SelectedIndexChanged += (_, _) => { if (!loading) Forget.Enabled = Devices.SelectedItem is Row; };
        List<Control> ways = [About, Privacy,
            Ui.Group(SyncPage.WifiTitle, Ui.Label(Words.Of("Both devices are on the same Wi-Fi, with Daily Finds open. No account is needed. Windows may ask whether Daily Finds may use the network. Choose Allow, or the other device cannot find this one.")),
                Ui.Row(ShowHere, TypeHere), Ui.Label(SyncPage.DevicesTitle), Devices, Forget),
            Ui.Group(SyncPage.CloudTitle(SyncWay.Dropbox), Ui.Label(SyncPage.CloudNote(SyncWay.Dropbox)), DropboxLine, Cloud)];
        if (page.HasGoogle)
            ways.Add(Ui.Group(SyncPage.CloudTitle(SyncWay.Google), Ui.Label(SyncPage.CloudNote(SyncWay.Google)), GoogleLine, Google));
        if (page.HasCode)
            ways.Add(Ui.Group(SyncPage.CodeTitle, Ui.Label(SyncPage.CodeNote), CodeLine, Ui.Row(CodeButton, TypeCode), Ui.Row(NewCode, StopCode)));
        var body = Ui.Column([.. ways]);
        Controls.Add(Ui.Stack(body, body, Status, Ui.Row(Now, close)));
        syncing.Told += Told;
        Reload();
        if (connect?.Count > 0) Shown += (_, _) => BeginInvoke(() => _ = Do(() => Connect(connect)));
    }

    private async Task Connect(IReadOnlyList<SyncWay> ways)
    {
        if (ways.Contains(SyncWay.Google) && !syncing.Google.Connected) await Change(SyncWay.Google);
        if (ways.Contains(SyncWay.Dropbox) && !syncing.Dropbox.Connected) await Change(SyncWay.Dropbox);
        if (IsDisposed) return;
        if (ways.Contains(SyncWay.Code) && page.HasCode && !syncing.Code.Connected)
        {
            CodeButton.Focus();
            Say((Status.Text + " " + SyncPage.CodeNext).Trim());
        }
        if (!ways.Contains(SyncWay.Wifi)) return;
        if (!CodeButton.Focused) ShowHere.Focus();
        Say((Status.Text + " " + SyncPage.WifiNext).Trim());
    }

    private void Told() { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(Reload); } catch (InvalidOperationException) { } }

    internal void Reload()
    {
        if (IsDisposed) return;
        object[] rows = [.. page.Devices.Select(row => new Row(row.Peer, row.Text))];
        if (rows.Length == 0) rows = [SyncPage.NoDevice];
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
        Show(DropboxLine, Cloud, SyncWay.Dropbox);
        Show(GoogleLine, Google, SyncWay.Google);
        if (page.Line(SyncWay.Code) is var code && CodeLine.Text != code) CodeLine.Text = code;
        if (CodeButton.Text != page.CodeButton) CodeButton.Text = page.CodeButton;
        bool on = page.Connected(SyncWay.Code);
        if (!on && StopCode.Focused || !page.CanChangeCode && NewCode.Focused) CodeButton.Focus();
        (NewCode.Enabled, StopCode.Enabled) = (page.CanChangeCode, on);
        Now.Enabled = page.CanSync;
    }

    private void Show(TextBox line, Button button, SyncWay way)
    {
        if (page.Line(way) is var text && line.Text != text) line.Text = text;
        if (page.Button(way) is var name && button.Text != name) button.Text = name;
    }

    internal void Say(string text) => Ui.Say(Status, text);

    private void Connected(SyncPeer? peer)
    {
        Reload();
        if (peer != null) Say(SyncPage.Joined(peer));
    }

    /// <summary>One thing at a time, and never an error box from something that ran in the background.</summary>
    private async Task Do(Func<Task> work)
    {
        if (busy) { Say(SyncPage.Busy); return; }
        busy = true;
        try { await work(); }
        catch (Exception error) { if (!IsDisposed) Say(Syncing.Explain(error)); }
        finally { busy = false; }
        if (!IsDisposed) Reload();
    }

    internal async Task ForgetSelected()
    {
        if (Devices.SelectedItem is not Row { Peer: var peer }) return;
        if (!Ask(SyncPage.AskForget(peer))) return;
        Say(SyncPage.Disconnecting);
        string said = await page.Forget(peer);
        if (IsDisposed) return;
        Reload();
        Say(said);
    }

    internal async Task Change(SyncWay way)
    {
        if (!page.Connected(way)) { if (way == SyncWay.Google ? ConnectGoogle() : ConnectDropbox()) Say(SyncPage.Joined(way)); return; }
        if (!Ask(SyncPage.AskStop(way))) return;
        Say(SyncPage.Disconnecting);
        string said = await page.Stop(way);
        if (!IsDisposed) Say(said);
    }

    internal async Task MakeOrShowCode()
    {
        if (!page.Connected(SyncWay.Code))
        {
            Say(SyncPage.MakingCode);
            await page.MakeCode();
            if (IsDisposed) return;
            Reload();
            Say(page.JoinedCode);
        }
        ShowCode();
    }

    internal async Task ChangeCode()
    {
        if (!AskCarefully(SyncPage.AskNewCode)) return;
        Say(SyncPage.MakingCode);
        string said = await page.ChangeCode();
        if (IsDisposed) return;
        Reload();
        Say(said);
        ShowCode();
    }

    internal async Task DisconnectCode()
    {
        if (!Ask(SyncPage.AskStopCode)) return;
        bool delete = !syncing.Code.Ended && AskCarefully(SyncPage.AskDelete);
        Say(SyncPage.Disconnecting);
        string said = await page.DisconnectCode(delete);
        if (IsDisposed) return;
        Reload();
        Say(said);
    }

    internal async Task SyncNow()
    {
        Say(SyncPage.SyncingNow);
        string said = await page.SyncNow();
        if (!IsDisposed) Say(said);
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
    private readonly Syncing syncing;
    private readonly CancellationTokenSource stop = new();
    internal TextBox Number { get; } = new() { AccessibleName = SyncPage.NumberName, ReadOnly = true, TextAlign = HorizontalAlignment.Center };
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
    internal SyncPeer? Connected { get; private set; }

    internal ShowNumberDialog(Syncing syncing)
    {
        this.syncing = syncing;
        Text = SyncPage.ConnectTitle;
        ClientSize = new(660, 240);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Number.Font = new(Font.FontFamily, 24);
        var cancel = new Button { Text = Words.Of("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        string how = SyncPage.NumberHow;
        AccessibleDescription = how;
        Controls.Add(Ui.Stack(Number, Ui.Label(how), Number, Status, Ui.Row(cancel)));
        FormClosed += (_, _) => stop.Cancel();
        Shown += (_, _) => { Number.Focus(); _ = Wait(); };
    }

    internal async Task Wait()
    {
        Connected = await SyncPage.ShowNumber(syncing, (number, said) =>
        {
            if (IsDisposed) return;
            Number.Text = number;
            if (said != null) Ui.Say(Status, said);
        }, stop.Token);
        if (Connected != null && !IsDisposed) DialogResult = DialogResult.OK;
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
    protected virtual string Starting => SyncPage.Connecting;

    protected ConnectDialog(string title, Size size) : base(title, size)
    {
        Ok.Text = SyncPage.Connect;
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
    internal TextBox Number { get; } = new() { AccessibleName = SyncPage.TypeName, MaxLength = 20 };
    protected override TextBox Box => Number;
    internal SyncPeer? Connected { get; private set; }

    internal TypeNumberDialog(Syncing syncing) : base(SyncPage.ConnectTitle, new(660, 240))
    {
        this.syncing = syncing;
        string how = SyncPage.TypeHow;
        AccessibleDescription = how;
        Fill(Ui.Stack(Number, Ui.Label(how), Ui.Label(Words.Of("&Number, 6 digits:")), Number, Status));
        Shown += (_, _) => Number.Focus();
    }

    protected override async Task Connect(CancellationToken c) =>
        Connected = await SyncPage.TypeNumber(syncing, Number.Text, c);
}

/// <summary>The code, to be typed or pasted on other devices.</summary>
internal sealed class ShowCodeDialog : AppearanceForm
{
    internal TextBox Code { get; } = new() { AccessibleName = SyncPage.CodeShownName, ReadOnly = true, Width = 600 };
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, Width = 600 };
    internal Button Copy { get; }

    internal ShowCodeDialog(SyncPage page, Action<string> copy)
    {
        Text = SyncPage.CodeShownTitle;
        ClientSize = new(660, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Code.Text = page.CodeText;
        string how = page.CodeShownHow;
        AccessibleDescription = how;
        Copy = Ui.Button(SyncPage.CopyCode, () =>
        {
            try { copy(page.CodeToCopy); Ui.Say(Status, SyncPage.CodeCopied); }
            catch (System.Runtime.InteropServices.ExternalException) { Ui.Say(Status, Words.Of("Another program is using the clipboard. Try again.")); }
        });
        var close = new Button { Text = Words.Of("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;
        Controls.Add(Ui.Column(Ui.Label(how), Code, Ui.Row(Copy, close), Status));
        Shown += (_, _) => { Code.Focus(); Code.Select(0, 0); };
    }
}

internal sealed class TypeCodeDialog : ConnectDialog
{
    private readonly Syncing syncing;
    internal TextBox Code { get; } = new() { AccessibleName = SyncPage.CodeTypeName, MaxLength = 200 };
    protected override TextBox Box => Code;

    internal TypeCodeDialog(Syncing syncing) : base(SyncPage.CodeTypeTitle, new(660, 260))
    {
        this.syncing = syncing;
        string how = SyncPage.CodeTypeHow;
        AccessibleDescription = how;
        Fill(Ui.Stack(Code, Ui.Label(how), Ui.Label(Words.Of("Sync &code, 30 digits:")), Code, Status));
        Shown += (_, _) => Code.Focus();
    }

    protected override Task Connect(CancellationToken c) => syncing.TypeCode(Code.Text, c);
}

internal sealed class DropboxDialog : ConnectDialog
{
    private readonly Syncing syncing;
    internal TextBox Code { get; } = new() { AccessibleName = SyncPage.CodeName, MaxLength = 500, Width = 520 };
    internal Button Open { get; }
    protected override TextBox Box => Code;

    internal DropboxDialog(Syncing syncing, Action<Uri> open) : base(SyncPage.DropboxTitle, new(580, 330))
    {
        this.syncing = syncing;
        string how = SyncPage.DropboxHow;
        AccessibleDescription = how;
        Open = Ui.Button(SyncPage.OpenDropbox, () =>
        {
            try { open(syncing.Dropbox.SignIn()); Ui.Say(Status, SyncPage.DropboxOpens); Code.Focus(); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { Ui.Say(Status, SyncPage.NoBrowser); }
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
    protected override string Starting => SyncPage.GoogleOpens;

    internal GoogleDialog(Syncing syncing, Action<Uri> open) : base(SyncPage.GoogleTitle, new(580, 350))
    {
        (this.syncing, this.open) = (syncing, open);
        Ok.Text = SyncPage.OpenGoogle;
        string how = SyncPage.GoogleHow;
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
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new GoogleException(SyncPage.NoBrowser, error); }
    }

    protected override async Task Connect(CancellationToken c)
    {
        try { await syncing.ConnectGoogle(address => { page = address; Show(address); }, c); }
        finally { page = null; }
    }
}
