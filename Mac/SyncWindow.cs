using AuthenticationServices;

namespace DailyFinds;

/// <summary>Every way to keep devices the same. Any of them can be on at once.</summary>
internal sealed partial class SyncWindow
{
    private readonly NSTextField status = Ui.Note("", 620);
    private readonly PickTable list = new() { HeaderView = null, AllowsMultipleSelection = false, AllowsEmptySelection = false, RowHeight = 24, Style = NSTableViewStyle.FullWidth };
    private readonly NSTextField dropboxLine = Ui.Note("", 600), googleLine = Ui.Note("", 600), codeLine = Ui.Note("", 600);
    private NSButton forget = null!, dropbox = null!, google = null!, code = null!, newCode = null!, stopCode = null!, now = null!;

    internal AnswerWindow Window { get; } = new(new(0, 0, 680, 640)) { Title = SyncPage.Title, ContentMinSize = new(660, 420) };
    internal string Status { get => status.StringValue; private set => status.StringValue = value; }
    private int Row => (int)list.SelectedRow;

    private static bool AskFirst(string text) => Ui.Ask(Ui.Box(text, "", "Disconnect", "Cancel"));

    /// <summary>Return and Escape both choose the careful answer.</summary>
    internal static bool AskBetween(string text, string yes, string no)
    {
        var box = Ui.Box(text, "", yes, no);
        (box.Buttons[0].KeyEquivalent, box.Buttons[1].KeyEquivalent) = ("", "\r");
        // A button has only one key of its own, and in a box like this the Mac does not even listen to a Return that was moved.
        var keys = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, key =>
        {
            if (key.KeyCode is not (53 or 36 or 76) || !box.Window.IsVisible) return key;
            box.Buttons[1].PerformClick(box.Buttons[1]);
            return null!;
        });
        try { return Ui.Ask(box); }
        finally { NSEvent.RemoveMonitor(keys); }
    }
    private static void CopyText(string text) { NSPasteboard.GeneralPasteboard.ClearContents(); NSPasteboard.GeneralPasteboard.SetStringForType(text, NSPasteboardType.String.GetConstant()!); }

    private void Build()
    {
        list.AddColumn(new NSTableColumn("device") { ResizingMask = NSTableColumnResizing.Autoresizing });
        list.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform;
        Ui.Name(list, "Connected devices");
        list.DataSource = new Rows(this);
        list.Delegate = new Look(this);
        list.Stopped += () => Window.PerformClose(null);
        list.Removed += () => _ = Forget();
        var about = Ui.Reading("About syncing", out var text);
        text.Value = SyncPage.About;
        about.HeightAnchor.ConstraintEqualTo(110).Active = true;
        var showHere = Ui.Button(Ui.Plain(SyncPage.ShowHere), ShowHere);
        forget = Ui.Button(Ui.Plain(SyncPage.ForgetDevice), () => _ = Forget());
        dropbox = Ui.Button(" ", () => _ = Change(SyncWay.Dropbox));
        google = Ui.Button(" ", () => _ = Change(SyncWay.Google));
        code = Ui.Button(" ", () => _ = MakeOrShowCode());
        newCode = Ui.Button(Ui.Plain(SyncPage.NewCode), () => _ = ChangeCode());
        stopCode = Ui.Button(Ui.Plain(SyncPage.StopCode), () => _ = DisconnectCode());
        now = Ui.Button(Ui.Plain(SyncPage.SyncAtOnce), () => _ = SyncNow());
        var devices = Ui.Scroll(list);
        devices.HeightAnchor.ConstraintEqualTo(80).Active = true;
        List<NSView> parts = [about, Ui.Button(Ui.Plain(SyncPage.PrivacyButton), OpenPrivacy), Ui.Heading(SyncPage.WifiTitle),
            Ui.Note("Both devices are on the same Wi-Fi, with Daily Finds open. No account is needed. macOS may ask whether Daily Finds may find devices on your local network, and whether it may accept connections. Choose Allow, or the devices cannot find each other.", 600),
            Ui.Row(showHere, Ui.Button(Ui.Plain(SyncPage.TypeHere), TypeHere)), Ui.Label(Ui.Plain(SyncPage.DevicesTitle)), devices, forget];
        void Cloud(SyncWay way, NSTextField line, NSButton button) => parts.AddRange([Ui.Heading(SyncPage.CloudTitle(way)), Ui.Note(SyncPage.CloudNote(way), 600), line, button]);
        Cloud(SyncWay.Dropbox, dropboxLine, dropbox);
        if (page.HasGoogle) Cloud(SyncWay.Google, googleLine, google);
        if (page.HasCode) parts.AddRange([Ui.Heading(SyncPage.CodeTitle), Ui.Note(SyncPage.CodeNote, 600), codeLine, Ui.Row(code, Ui.Button(Ui.Plain(SyncPage.TypeCodeHere), () => _ = TypeCode())), Ui.Row(newCode, stopCode)]);
        var column = Ui.Column([.. parts]);
        Ui.Wide(column, about, devices);
        var body = new TopView { TranslatesAutoresizingMaskIntoConstraints = false };
        Ui.Fill(body, column, 12);
        var scroll = new NSScrollView { HasVerticalScroller = true, DrawsBackground = false, DocumentView = body, TranslatesAutoresizingMaskIntoConstraints = false };
        body.WidthAnchor.ConstraintEqualTo(scroll.ContentView.WidthAnchor).Active = true;
        body.TopAnchor.ConstraintEqualTo(scroll.ContentView.TopAnchor).Active = true;
        body.LeadingAnchor.ConstraintEqualTo(scroll.ContentView.LeadingAnchor).Active = true;
        var all = Ui.Column(scroll, status, Ui.Row(now, Ui.Button("Close", () => Window.PerformClose(null))));
        Ui.Wide(all, scroll, status);
        Ui.Fill(Window.ContentView!, all);
        Window.InitialFirstResponder = text;
        Ui.TabOrder(Window);
    }

    private void ShowRows()
    {
        nint keep = Math.Clamp(list.SelectedRow, 0, Texts.Count - 1);
        list.ReloadData();
        list.SelectRow(keep, false);
    }

    private void ShowLines()
    {
        // A button that cannot be used any more would send the focus somewhere else.
        if (peers.Count == 0 && Window.FirstResponder == forget) Window.MakeFirstResponder(list);
        forget.Enabled = peers.Count > 0;
        now.Enabled = page.CanSync;
        Show(dropboxLine, dropbox, SyncWay.Dropbox);
        Show(googleLine, google, SyncWay.Google);
        if (page.Line(SyncWay.Code) is var line && codeLine.StringValue != line) codeLine.StringValue = line;
        if (Ui.Plain(page.CodeButton) is var name && code.Title != name) code.Title = name;
        bool on = page.Connected(SyncWay.Code);
        if (!on && Window.FirstResponder == stopCode || !page.CanChangeCode && Window.FirstResponder == newCode) Window.MakeFirstResponder(code);
        (newCode.Enabled, stopCode.Enabled) = (page.CanChangeCode, on);
    }

    private void Show(NSTextField line, NSButton button, SyncWay way)
    {
        if (page.Line(way) is var text && line.StringValue != text) line.StringValue = text;
        if (Ui.Plain(page.Button(way)) is var name && button.Title != name) button.Title = name;
    }

    internal void Run()
    {
        if (connect.Count > 0) Services.Post(() => _ = Do(Connect));
        try { Window.Run(); }
        finally { Closed(); Window.Dispose(); }
    }

    private sealed class Rows(SyncWindow window) : NSTableViewDataSource
    {
        public override nint GetRowCount(NSTableView tableView) => window.Texts.Count;
    }

    private sealed class Look(SyncWindow window) : NSTableViewDelegate
    {
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row) => Ui.Label(window.Texts[(int)row]);
    }
}

internal sealed partial class ConnectBox
{
    private readonly NSTextField status = Ui.Note("", 560);
    private readonly NSTextField? entry;
    private readonly NSButton? page;
    private readonly NSButton main;
    private readonly string? announced;

    internal AnswerWindow Window { get; } = new(new(0, 0, 600, 300));
    internal string Status { get => status.StringValue; private set => status.StringValue = value; }
    internal string Text { get => entry?.StringValue ?? ""; set { if (entry != null) entry.StringValue = value; } }

    /// <param name="open">A button that opens a page, before something can be put in the field.</param>
    private ConnectBox(string title, string how, string? field, string? go, string? open, Action<string> speak, bool fixedText = false)
    {
        this.speak = speak;
        Last = this;
        Window.Title = title;
        List<NSView> parts = [Ui.Note(how, 560)];
        if (open != null) parts.Add(page = Ui.Button(Ui.Plain(open), () => OpenPage()));
        if (field != null)
        {
            entry = new NSTextField { Editable = !fixedText, Selectable = true };
            Ui.Name(entry, field);
            entry.WidthAnchor.ConstraintEqualTo(540).Active = true;
            parts.Add(Ui.Label(field + ":"));
            parts.Add(entry);
            if (fixedText) announced = field;
        }
        parts.Add(status);
        var cancel = Ui.Button(go == null && open != null ? "Close" : "Cancel", () => Window.PerformClose(null));
        main = go == null ? cancel : Ui.Button(Ui.Plain(go), () => _ = Try());
        if (go != null) main.KeyEquivalent = "\r";
        parts.Add(go == null ? cancel : Ui.Row(main, cancel));
        var all = Ui.Column([.. parts]);
        Ui.Wide(all, status);
        Ui.Fill(Window.ContentView!, all);
        Window.InitialFirstResponder = (fixedText ? entry : page ?? (NSView?)entry) ?? main;
    }

    private void Focus() => Window.MakeFirstResponder(entry ?? (NSView)main);
    private void Finish() => Window.Finish();

    /// <returns>True when it is connected.</returns>
    internal bool Run()
    {
        first?.Invoke();
        // Text that cannot be changed is not always read when a window opens.
        if (announced != null) { Ui.Closed(); speak($"{announced}: {Text}"); }
        try { return Window.Run(); }
        finally { Closing(); session?.Cancel(); session = null; Window.Dispose(); }
    }

    // ---- Signing in at Google ----

    /// <summary>Tests take the place of this.</summary>
    internal static Func<Syncing, Uri, bool>? Browser { get; set; }
    private static ASWebAuthenticationSession? session;
    private static readonly Anchor anchor = new();

    /// <summary>Apple's own window for signing in, with the browser that the user chose. It gives the answer to this app only.</summary>
    private static bool Open(Syncing syncing, Uri address, Func<Uri, bool> open)
    {
        if (Browser != null) return Browser(syncing, address);
        if (syncing.Google.Scheme is not { } scheme) return open(address);
        var before = session;
        session = null;
        before?.Cancel();
        ASWebAuthenticationSession? mine = null;
        void Back(NSUrl? back, NSError? error) => Services.Post(() =>
        {
            // One that was closed to open a new one says nothing about the new one.
            if (session != mine) return;
            session = null;
            syncing.Google.Returned(back == null ? null : new Uri(back.AbsoluteString!));
        });
        var page = new NSUrl(address.AbsoluteUri);
        if (OperatingSystem.IsMacOSVersionAtLeast(14, 4)) mine = new(page, ASWebAuthenticationSessionCallback.Create(scheme), Back);
        else mine = new(page, scheme, Back);
        mine.PresentationContextProvider = anchor;
        session = mine;
        return mine.Start();
    }

    private sealed class Anchor : NSObject, IASWebAuthenticationPresentationContextProviding
    {
        public NSWindow GetPresentationAnchor(ASWebAuthenticationSession session) => NSApplication.SharedApplication.ModalWindow ?? NSApplication.SharedApplication.MainWindow ?? new NSWindow();
    }
}
