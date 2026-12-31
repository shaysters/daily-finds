using AuthenticationServices;

namespace DailyFinds;

/// <summary>Every way to keep devices the same. Any of them can be on at once.</summary>
internal sealed class SyncScreen : Screen
{
    private readonly SyncPage page;
    private readonly SyncWay[] ways;
    private readonly bool first;
    private bool busy, begun;

    /// <param name="connect">What was ticked in setup, to be connected at once. Null when this is opened from Settings.</param>
    internal SyncScreen(Services app, IReadOnlyList<SyncWay>? connect = null) : base(app, SyncPage.Title)
    {
        page = new(app.Syncing, TimeProvider.System);
        ways = [.. connect ?? []];
        first = connect != null;
        if (!first) return;
        NavigationItem.RightBarButtonItem = new(UIBarButtonSystemItem.Done, (_, _) => Leave());
        // A swipe would leave before new picks are looked for.
        ModalInPresentation = true;
    }

    protected override IReadOnlyList<Part> Build()
    {
        Row Does(string key, string text, Func<Task> work) => new(key, Plain(text), RowKind.Button, () => _ = Do(work));
        List<Part> all =
        [
            new("", [new("about", SyncPage.AboutOnPhone), new("privacy", Plain(SyncPage.PrivacyButton), RowKind.Button, async () => Say(SyncPage.PrivacyOpened(await Browse(AppInfo.Privacy))))]),
            new(SyncPage.WifiTitle,
            [
                new("wifi", "Both devices are on the same Wi-Fi, with Daily Finds open. No account is needed. If you are asked whether Daily Finds may find devices on your local networks, allow it."),
                Does("show", SyncPage.ShowHere, ShowNumber), Does("type", SyncPage.TypeHere, TypeNumber)
            ]),
            new(Plain(SyncPage.DevicesTitle), page.Devices is { Count: > 0 } devices
                ? [.. devices.SelectMany(row => new[] { new Row("at " + row.Peer.Id, row.Text), Does("stop " + row.Peer.Id, "Disconnect " + row.Peer.Name, () => Forget(row.Peer)) })]
                : [new("none", SyncPage.NoDevice)])
        ];
        // Always the same number of parts, so lines can be changed where they are.
        foreach (var way in page.HasGoogle ? new[] { SyncWay.Google, SyncWay.Dropbox } : [SyncWay.Dropbox])
            all.Add(new(SyncPage.CloudTitle(way), [new("line", page.Line(way)), Does("change", page.Button(way), () => Change(way))], SyncPage.CloudNote(way)));
        if (page.HasCode)
        {
            List<Row> rows = [new("line", page.Line(SyncWay.Code)), Does("code", page.CodeButton, MakeOrShowCode), Does("type", SyncPage.TypeCodeHere, TypeCode)];
            if (page.CanChangeCode) rows.Add(Does("new", SyncPage.NewCode, ChangeCode));
            if (page.Connected(SyncWay.Code)) rows.Add(Does("stop", SyncPage.StopCode, DisconnectCode));
            all.Add(new(SyncPage.CodeTitle, rows, SyncPage.CodeNote));
        }
        all.Add(new("All of them", [page.CanSync ? Does("now", SyncPage.SyncAtOnce, SyncNow) : new("now", Plain(SyncPage.SyncAtOnce) + ", when a device or an account is connected")]));
        return all;
    }

    public override void ViewWillAppear(bool animated) { base.ViewWillAppear(animated); App.Syncing.Told -= Told; App.Syncing.Told += Told; }
    public override void ViewDidDisappear(bool animated) { App.Syncing.Told -= Told; base.ViewDidDisappear(animated); }
    private void Told() => UIApplication.SharedApplication.BeginInvokeOnMainThread(Refresh);

    protected override void Came()
    {
        if (begun) return;
        begun = true;
        if (ways.Length > 0) _ = Do(Connect);
    }

    internal void Leave()
    {
        App.Connected();
        PresentingViewController?.DismissViewController(true, null);
    }

    public override bool AccessibilityPerformEscape()
    {
        if (!first) return base.AccessibilityPerformEscape();
        Leave();
        return true;
    }

    /// <summary>One thing at a time. What goes wrong is said, and closes nothing.</summary>
    private async Task Do(Func<Task> work)
    {
        if (busy) { Say(SyncPage.Busy); return; }
        busy = true;
        try { await work(); }
        catch (Exception error) { Say(Syncing.Explain(error)); }
        finally { busy = false; }
        Refresh();
    }

    /// <summary>Goes on with what was ticked in setup, one after the other.</summary>
    private async Task Connect()
    {
        foreach (var way in new[] { SyncWay.Google, SyncWay.Dropbox }.Where(way => ways.Contains(way) && !page.Connected(way) && (way != SyncWay.Google || page.HasGoogle)).ToList())
        {
            await Change(way);
            // Nobody is asked twice for what they connected or closed.
            Services.Try(() => App.Syncing.Plan([.. App.Syncing.Planned.Where(one => one != way)]));
        }
        if (ways.Contains(SyncWay.Code) && page.HasCode && !page.Connected(SyncWay.Code)) Say((Line + " " + SyncPage.CodeNext).Trim());
        if (ways.Contains(SyncWay.Wifi)) Say((Line + " " + SyncPage.WifiNext).Trim());
    }

    private Task<bool> Ask(string text, string yes = "Disconnect", string no = "Cancel")
    {
        var answer = new TaskCompletionSource<bool>();
        var box = UIAlertController.Create(SyncPage.Title, text, UIAlertControllerStyle.Alert);
        box.AddAction(UIAlertAction.Create(no, UIAlertActionStyle.Cancel, _ => answer.TrySetResult(false)));
        box.AddAction(UIAlertAction.Create(yes, UIAlertActionStyle.Default, _ => answer.TrySetResult(true)));
        Show(box);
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
        if (!page.Connected(way)) { if (await Show(way == SyncWay.Google ? Google() : Dropbox())) Say(SyncPage.Joined(way)); return; }
        if (!await Ask(SyncPage.AskStop(way))) return;
        Say(SyncPage.Disconnecting);
        Say(await page.Stop(way));
    }

    private async Task SyncNow()
    {
        Say(SyncPage.SyncingNow);
        Say(await page.SyncNow());
    }

    // ---- Sync codes ----

    private async Task MakeOrShowCode()
    {
        if (!page.Connected(SyncWay.Code))
        {
            Say(SyncPage.MakingCode);
            await page.MakeCode();
            Refresh();
            Say(page.JoinedCode);
        }
        await ShowCode();
    }

    private async Task ChangeCode()
    {
        if (!await Ask(SyncPage.AskNewCode, SyncPage.AskNewYes)) return;
        Say(SyncPage.MakingCode);
        string said = await page.ChangeCode();
        Refresh();
        Say(said);
        await ShowCode();
    }

    private async Task DisconnectCode()
    {
        if (!await Ask(SyncPage.AskStopCode)) return;
        bool delete = !App.Syncing.Code.Ended && await Ask(SyncPage.AskDelete, SyncPage.AskDeleteYes, SyncPage.AskDeleteNo);
        Say(SyncPage.Disconnecting);
        Say(await page.DisconnectCode(delete));
    }

    private async Task ShowCode()
    {
        var next = new ConnectScreen(App, SyncPage.CodeShownTitle, page.CodeShownHow, SyncPage.CodeShownName, null) { Text = page.CodeText ?? "" };
        next.NavigationItem.LeftBarButtonItem = new(UIBarButtonSystemItem.Done, (_, _) => next.Close(false));
        next.Page = (Plain(SyncPage.CopyCode), () => { ToClipboard(page.CodeToCopy); next.Say(SyncPage.CodeCopied); });
        await Show(next);
    }

    /// <summary>Tests take the place of this.</summary>
    internal static Action<string> ToClipboard { get; set; } = text => UIPasteboard.General.String = text;

    private async Task TypeCode()
    {
        var next = new ConnectScreen(App, SyncPage.CodeTypeTitle, SyncPage.CodeTypeHow, SyncPage.CodeTypeName, SyncPage.Connect) { Digits = true, Long = true };
        next.Work = c => App.Syncing.TypeCode(next.Text, c);
        if (await Show(next)) Say(page.JoinedCode);
    }

    // ---- The pages that connect ----

    private Task<bool> Show(ConnectScreen next)
    {
        Show(new UINavigationController(next));
        return next.Answer;
    }

    private async Task ShowNumber()
    {
        SyncPeer? peer = null;
        var next = new ConnectScreen(App, SyncPage.ConnectTitle, SyncPage.NumberHow, SyncPage.NumberName, null);
        next.First = async c =>
        {
            peer = await SyncPage.ShowNumber(App.Syncing, (number, said) =>
            {
                next.Text = number;
                next.Say(said ?? $"{SyncPage.NumberName}: {number}");
            }, c);
            return peer != null;
        };
        if (await Show(next)) Say(SyncPage.Joined(peer!));
    }

    private async Task TypeNumber()
    {
        SyncPeer? peer = null;
        var next = new ConnectScreen(App, SyncPage.ConnectTitle, SyncPage.TypeHow, SyncPage.TypeName, SyncPage.Connect) { Digits = true };
        next.Work = async c => peer = await SyncPage.TypeNumber(App.Syncing, next.Text, c);
        if (await Show(next)) Say(SyncPage.Joined(peer!));
    }

    private ConnectScreen Dropbox()
    {
        var next = new ConnectScreen(App, SyncPage.DropboxTitle, SyncPage.DropboxHow, SyncPage.CodeName, SyncPage.Connect);
        next.Page = (Plain(SyncPage.OpenDropbox), async () => next.Say(await Browse(App.Syncing.Dropbox.SignIn()) ? SyncPage.DropboxOpens : SyncPage.NoBrowser));
        next.Work = c => App.Syncing.ConnectDropbox(next.Text, c);
        return next;
    }

    private ConnectScreen Google()
    {
        Uri? opened = null;
        void Open(Uri address) { if (!SignIn.Open(App.Syncing, address)) throw new GoogleException(SyncPage.NoBrowser); }
        return new(App, SyncPage.GoogleTitle, SyncPage.GoogleHow, null, Plain(SyncPage.OpenGoogle))
        {
            Starting = SyncPage.GoogleOpens,
            // The same page once more, when the first got lost.
            Again = () => { if (opened != null) Open(opened); },
            Work = async c =>
            {
                try { await App.Syncing.ConnectGoogle(address => { opened = address; Open(address); }, c); }
                finally { opened = null; }
            }
        };
    }
}

/// <summary>A page that stays open while it connects, and says what went wrong.</summary>
internal sealed class ConnectScreen : UIViewController
{
    private readonly Services app;
    private readonly string how;
    private readonly string? called, go;
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource<bool> answer = new();
    private readonly UILabel status = Words(""), number = Words("");
    private readonly UITextField entry = new() { BorderStyle = UITextBorderStyle.RoundedRect, Font = UIFont.PreferredBody!, AdjustsFontForContentSizeCategory = true, AutocorrectionType = UITextAutocorrectionType.No, AutocapitalizationType = UITextAutocapitalizationType.None };
    private bool busy, begun;
    private string text = "";

    /// <param name="called">What the number or the box is called. Null when there is none.</param>
    /// <param name="go">The main button. Without it, the number is only shown.</param>
    internal ConnectScreen(Services app, string title, string how, string? called, string? go)
    {
        (this.app, this.how, this.called, this.go) = (app, how, called, go);
        Title = title;
        // A swipe would lose a number that is showing.
        ModalInPresentation = true;
        NavigationItem.LeftBarButtonItem = new(UIBarButtonSystemItem.Cancel, (_, _) => Close(false));
    }

    /// <summary>True when it is connected, once this is gone.</summary>
    internal Task<bool> Answer => answer.Task;
    /// <summary>What the main button does.</summary>
    internal Func<CancellationToken, Task> Work { get; set; } = _ => Task.CompletedTask;
    /// <summary>Used instead while that is busy.</summary>
    internal Action? Again { get; set; }
    /// <summary>What happens as soon as this is there. True closes it.</summary>
    internal Func<CancellationToken, Task<bool>>? First { get; set; }
    internal (string Text, Action Run)? Page { get; set; }
    internal string Starting { get; set; } = SyncPage.Connecting;
    internal bool Digits { get; set; }
    /// <summary>Not a number that a message could bring.</summary>
    internal bool Long { get; set; }
    internal string Status => status.Text ?? "";

    internal string Text
    {
        get => called != null && go != null ? entry.Text ?? "" : text;
        set { text = value; if (go == null) number.Text = value; else entry.Text = value; }
    }

    internal void Say(string text)
    {
        if (stop.IsCancellationRequested) return;
        status.Text = text;
        app.Speak(text);
    }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.SystemGroupedBackground;
        var column = new UIStackView { Axis = UILayoutConstraintAxis.Vertical, Spacing = 12, TranslatesAutoresizingMaskIntoConstraints = false };
        // Each step is a stop of its own.
        foreach (string step in how.Split('\n')) column.AddArrangedSubview(Words(step));
        if (Page is { } page) column.AddArrangedSubview(Button(page.Text, page.Run));
        if (called != null)
        {
            var label = Words(called + ":");
            column.AddArrangedSubview(label);
            if (go == null)
            {
                number.Font = UIFont.PreferredTitle1!;
                column.AddArrangedSubview(number);
            }
            else
            {
                // The box says its own name.
                label.IsAccessibilityElement = false;
                entry.AccessibilityLabel = called;
                if (Digits) { entry.KeyboardType = UIKeyboardType.NumberPad; if (!Long) entry.TextContentType = UITextContentType.OneTimeCode; }
                entry.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
                column.AddArrangedSubview(entry);
            }
        }
        if (go != null) column.AddArrangedSubview(Button(go, () => _ = Try()));
        column.AddArrangedSubview(status);
        var scroll = new UIScrollView { TranslatesAutoresizingMaskIntoConstraints = false };
        scroll.AddSubview(column);
        View.AddSubview(scroll);
        var room = View.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            scroll.TopAnchor.ConstraintEqualTo(room.TopAnchor), scroll.LeadingAnchor.ConstraintEqualTo(room.LeadingAnchor), scroll.TrailingAnchor.ConstraintEqualTo(room.TrailingAnchor), scroll.BottomAnchor.ConstraintEqualTo(View.KeyboardLayoutGuide.TopAnchor),
            column.TopAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TopAnchor, 16), column.BottomAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.BottomAnchor, -16),
            column.LeadingAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.LeadingAnchor, 16), column.TrailingAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.TrailingAnchor, -16)]);
    }

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (begun || First == null) return;
        begun = true;
        _ = Begin(First);
    }

    private async Task Begin(Func<CancellationToken, Task<bool>> first) { if (await first(stop.Token)) Close(true); }

    internal async Task Try()
    {
        if (busy)
        {
            try { Again?.Invoke(); } catch (GoogleException error) { Say(error.Message); }
            return;
        }
        busy = true;
        Say(Starting);
        try { await Work(stop.Token); Close(true); }
        catch (Exception error) { Say(Syncing.Explain(error)); }
        finally { busy = false; }
    }

    internal void Close(bool done)
    {
        if (stop.IsCancellationRequested) return;
        stop.Cancel();
        if (PresentingViewController is { } under) under.DismissViewController(true, () => answer.TrySetResult(done)); else answer.TrySetResult(done);
    }

    public override bool AccessibilityPerformEscape() { Close(false); return true; }

    private static UILabel Words(string text) => new() { Text = text, Lines = 0, Font = UIFont.PreferredBody!, AdjustsFontForContentSizeCategory = true };

    private static UIButton Button(string text, Action run)
    {
        var button = UIButton.FromType(UIButtonType.System);
        button.SetTitle(text, UIControlState.Normal);
        button.TitleLabel!.Font = UIFont.PreferredHeadline!;
        button.TitleLabel.AdjustsFontForContentSizeCategory = true;
        button.TitleLabel.Lines = 0;
        button.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
        button.TouchUpInside += (_, _) => run();
        return button;
    }
}

/// <summary>Apple's own page for signing in. It gives the answer to this app only.</summary>
internal static class SignIn
{
    private static ASWebAuthenticationSession? session;
    private static readonly Anchor anchor = new();

    internal static bool Open(Syncing syncing, Uri address)
    {
        if (syncing.Google.Scheme is not { } scheme) return false;
        var before = session;
        session = null;
        before?.Cancel();
        ASWebAuthenticationSession? mine = null;
        void Back(NSUrl? back, NSError? error) => UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            // One that was closed to open a new one says nothing about the new one.
            if (session != mine) return;
            session = null;
            syncing.Google.Returned(back == null ? null : new Uri(back.AbsoluteString!));
        });
        var page = new NSUrl(address.AbsoluteUri);
        if (OperatingSystem.IsIOSVersionAtLeast(17, 4)) mine = new(page, ASWebAuthenticationSessionCallback.Create(scheme), Back);
        else mine = new(page, scheme, Back);
        mine.PresentationContextProvider = anchor;
        session = mine;
        return mine.Start();
    }

    private sealed class Anchor : NSObject, IASWebAuthenticationPresentationContextProviding
    {
        // Someone just pressed a button, so there is one.
        public UIWindow GetPresentationAnchor(ASWebAuthenticationSession session) =>
            UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>().SelectMany(scene => scene.Windows).OrderByDescending(window => window.IsKeyWindow).First();
    }
}
