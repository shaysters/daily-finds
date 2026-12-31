namespace DailyFinds;

/// <summary>Every way to keep devices the same. Any of them can be on at once.</summary>
internal sealed partial class SyncWindow
{
    private readonly Label status = new("") { Xalign = 0, UseUnderline = false, Wrap = true, MaxWidthChars = 80 };
    private readonly ListStore store = new(typeof(string));
    private readonly TreeView list = Ui.Named(new TreeView { HeadersVisible = false, EnableSearch = false }, "Connected devices");
    private readonly Label dropboxLine = Ui.Note(""), googleLine = Ui.Note(""), codeLine = Ui.Note("");
    private Button show = null!, forget = null!, dropbox = null!, google = null!, code = null!, newCode = null!, stopCode = null!, now = null!;

    internal Dialog Window { get; } = new() { Title = SyncPage.Title, TransientFor = Ui.Front, Modal = true };
    internal string Status { get => status.Text; private set => status.Text = value; }
    private int Row => list.Selection.GetSelected(out var at) ? store.GetPath(at).Indices[0] : -1;

    private static bool AskFirst(string text) => Ui.Ask(text, "", "&Disconnect", "&Cancel");

    private static bool AskBetween(string text, string yes, string no) => Ui.Ask(text, "", yes, no, safe: true);
    private static void CopyText(string text) { var board = Clipboard.Get(Gdk.Selection.Clipboard); board.Text = text; board.Store(); }

    private void Build()
    {
        status.Accessible.Role = Atk.Role.Statusbar;
        list.Model = store;
        list.AppendColumn("", new CellRendererText { Ypad = 4 }, "text", 0);
        list.Selection.Mode = SelectionMode.Browse;
        var about = Ui.Reading("About syncing", out var text, 110);
        text.Buffer.Text = SyncPage.About;
        text.Buffer.PlaceCursor(text.Buffer.StartIter);
        show = Ui.Button(SyncPage.ShowHere, ShowHere);
        forget = Ui.Button(SyncPage.ForgetDevice, () => _ = Forget());
        dropbox = Ui.Button(" ", () => _ = Change(SyncWay.Dropbox));
        google = Ui.Button(" ", () => _ = Change(SyncWay.Google));
        code = Ui.Button(" ", () => _ = MakeOrShowCode());
        newCode = Ui.Button(SyncPage.NewCode, () => _ = ChangeCode());
        stopCode = Ui.Button(SyncPage.StopCode, () => _ = DisconnectCode());
        now = Ui.Button(SyncPage.SyncAtOnce, () => _ = SyncNow());
        List<Widget> parts = [about, Ui.Row(Ui.Button(SyncPage.PrivacyButton, OpenPrivacy)), Ui.Heading(SyncPage.WifiTitle),
            Ui.Note("Both devices are on the same Wi-Fi, with Daily Finds open. No account is needed. If this computer has a firewall and the other device cannot find it, allow the ports 47826 to 47828 in the firewall, for both TCP and UDP."),
            Ui.Row(show, Ui.Button(SyncPage.TypeHere, TypeHere)), new Label(Ui.Keyed(SyncPage.DevicesTitle)) { UseUnderline = true, Xalign = 0, MnemonicWidget = list }, Ui.Scroll(list, 80), Ui.Row(forget)];
        void Cloud(SyncWay way, Label line, Button button) => parts.AddRange([Ui.Heading(SyncPage.CloudTitle(way)), Ui.Note(SyncPage.CloudNote(way)), line, Ui.Row(button)]);
        Cloud(SyncWay.Dropbox, dropboxLine, dropbox);
        if (page.HasGoogle) Cloud(SyncWay.Google, googleLine, google);
        if (page.HasCode) parts.AddRange([Ui.Heading(SyncPage.CodeTitle), Ui.Note(SyncPage.CodeNote), codeLine, Ui.Row(code, Ui.Button(SyncPage.TypeCodeHere, () => _ = TypeCode())), Ui.Row(newCode, stopCode)]);
        var body = Ui.Column([.. parts]);
        body.BorderWidth = 8;
        var all = Ui.Column(new ScrolledWindow { Child = body, HscrollbarPolicy = PolicyType.Never, ShadowType = ShadowType.None }, status, Ui.Row(now));
        Ui.Grow(all, all.Children[0]);
        Window.SetDefaultSize(680, 640);
        ((Box)Window.ContentArea).PackStart(all, true, true, 0);
        start = text;
        Window.FocusInEvent += (_, _) => SayMissed();
    }

    private TextView start = null!;

    private void ShowRows()
    {
        int keep = Math.Clamp(Row, 0, Texts.Count - 1);
        store.Clear();
        foreach (string text in Texts) store.AppendValues(text);
        using var path = new TreePath([keep]);
        list.SetCursor(path, null, false);
    }

    private void ShowLines()
    {
        // A button that cannot be used any more would send the focus somewhere else.
        if (peers.Count == 0 && forget.HasFocus) list.GrabFocus();
        forget.Sensitive = peers.Count > 0;
        now.Sensitive = page.CanSync;
        Show(dropboxLine, dropbox, SyncWay.Dropbox);
        Show(googleLine, google, SyncWay.Google);
        if (page.Line(SyncWay.Code) is var line && codeLine.Text != line) codeLine.Text = line;
        if (Ui.Keyed(page.CodeButton) is var name && code.Label != name) code.Label = name;
        bool on = page.Connected(SyncWay.Code);
        if (!on && stopCode.HasFocus || !page.CanChangeCode && newCode.HasFocus) code.GrabFocus();
        (newCode.Sensitive, stopCode.Sensitive) = (page.CanChangeCode, on);
    }

    private void Show(Label line, Button button, SyncWay way)
    {
        if (page.Line(way) is var text && line.Text != text) line.Text = text;
        if (Ui.Keyed(page.Button(way)) is var name && button.Label != name) button.Label = name;
    }

    internal void Run()
    {
        if (connect.Count > 0) GLib.Idle.Add(() => { _ = Do(Connect); return false; });
        try { Ui.Run(Window, "&Close", null, start); }
        finally { Closed(); }
    }
}

internal sealed partial class ConnectBox
{
    private readonly Label status = new("") { Xalign = 0, UseUnderline = false, Wrap = true, MaxWidthChars = 70 };
    private readonly Entry? entry;
    private readonly Button? page;
    private readonly Widget main;
    private readonly bool fixedText;
    private bool done;

    internal Dialog Window { get; }
    internal string Status { get => status.Text; private set => status.Text = value; }
    internal string Text { get => entry?.Text ?? ""; set { if (entry != null) entry.Text = value; } }

    /// <param name="open">A button that opens a page, before something can be put in the field.</param>
    private ConnectBox(string title, string how, string? field, string? go, string? open, Action<string> speak, bool fixedText = false)
    {
        (this.speak, this.fixedText) = (speak, fixedText);
        Last = this;
        Window = new() { Title = title, TransientFor = Ui.Front, Modal = true };
        Window.SetDefaultSize(600, 260);
        status.Accessible.Role = Atk.Role.Statusbar;
        // Orca says this when the box opens.
        Window.Accessible.Description = how;
        List<Widget> parts = [Ui.Note(how)];
        if (open != null) parts.Add(Ui.Row(page = Ui.Button(open, () => OpenPage())));
        if (field != null)
        {
            entry = Ui.Named(new Entry { IsEditable = !fixedText, ActivatesDefault = true, WidthChars = 40, MaxLength = 500 }, field);
            parts.Add(new Label(field + ":") { Xalign = 0, UseUnderline = false });
            parts.Add(entry);
        }
        parts.Add(status);
        ((Box)Window.ContentArea).PackStart(Ui.Column([.. parts]), true, true, 0);
        Window.ContentArea.BorderWidth = 12;
        var cancel = Window.AddButton(Ui.Keyed(go == null && open != null ? "&Close" : "&Cancel"), ResponseType.Cancel);
        main = go == null ? cancel : Window.AddButton(Ui.Keyed(go), ResponseType.Accept);
        Window.FocusInEvent += (_, _) => SyncWindow.SayMissed();
        Window.DefaultResponse = go == null ? ResponseType.Cancel : ResponseType.Accept;
    }

    private void Focus()
    {
        if (entry == null) { main.GrabFocus(); return; }
        entry.GrabFocus();
        entry.SelectRegion(0, -1);
    }

    private void Finish()
    {
        done = true;
        Window.Respond(ResponseType.Accept);
    }

    /// <returns>True when it is connected.</returns>
    internal bool Run()
    {
        Window.ContentArea.ShowAll();
        first?.Invoke();
        ((fixedText ? entry : page ?? (Widget?)entry) ?? main).GrabFocus();
        Ui.Opened(Window);
        try
        {
            while (!done && Window.Run() == (int)ResponseType.Accept) if (!done) _ = Try();
            return done;
        }
        finally { Closing(); Ui.Gone(Window); Ui.Finish(Window); }
    }

    private static bool Open(Syncing syncing, Uri address, Func<Uri, bool> open) => open(address);
}
