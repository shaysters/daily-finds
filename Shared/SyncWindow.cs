namespace DailyFinds;

/// <summary>What the window for syncing does on Mac and Linux. How it looks is made by each.</summary>
internal sealed partial class SyncWindow
{
    private readonly Syncing syncing;
    private readonly SyncPage page;
    private readonly IReadOnlyList<SyncWay> connect;
    private bool busy, closed;
    private static SyncWindow? last;

    /// <summary>Whether this window or one of its boxes is open.</summary>
    internal static bool IsOpen => last is { closed: false };

    /// <summary>What happened while the browser was in front is said when someone comes back, if it is still true.</summary>
    internal static void SayMissed()
    {
        if (Ui.TakeMissed() is not { } news) return;
        if (ConnectBox.Last is { IsOpen: true } box) box.Repeat(news);
        else if (IsOpen && last!.Status == news) last.Speak(news);
    }

    // Tests answer these.
    internal Func<string, bool> Ask;
    internal Func<SyncPeer?> ShowNumber, TypeNumber;
    internal Func<bool> ConnectDropbox, ConnectGoogle, ConnectCode;
    /// <summary>A question with the names of its two buttons, for what cannot be undone. Enter alone does not do it.</summary>
    internal Func<string, string, string, bool> Choose;
    internal Action ShowCode;
    internal Action<string> Copy = CopyText;
    internal Action<string> Speak = Ui.Announce;
    internal Action OpenPrivacy { get; }

    /// <summary>The devices as they are listed, or one row that says there are none.</summary>
    internal IReadOnlyList<string> Texts { get; private set; } = [];
    private IReadOnlyList<SyncPeer> peers = [];

    /// <param name="open">Opens a page in the browser.</param>
    /// <param name="connect">What was ticked in setup, to be connected at once.</param>
    internal SyncWindow(Syncing syncing, Func<Uri, bool> open, IReadOnlyList<SyncWay> connect)
    {
        (this.syncing, this.connect, page) = (syncing, connect, new(syncing, TimeProvider.System));
        Ask = AskFirst;
        ShowNumber = () => { var box = ConnectBox.ShowNumber(syncing, Speak); return box.Run() ? box.Peer : null; };
        TypeNumber = () => { var box = ConnectBox.TypeNumber(syncing, Speak); return box.Run() ? box.Peer : null; };
        ConnectDropbox = () => ConnectBox.Dropbox(syncing, open, Speak).Run();
        ConnectGoogle = () => ConnectBox.Google(syncing, open, Speak).Run();
        Choose = AskBetween;
        ConnectCode = () => ConnectBox.TypeCode(syncing, Speak).Run();
        ShowCode = () => ConnectBox.ShowCode(page, text => Copy(text), Speak).Run();
        OpenPrivacy = () => Say(SyncPage.ReadPrivacy(open));
        last = this;
        Build();
        syncing.Told += Told;
        Reload();
    }

    internal void Closed()
    {
        closed = true;
        syncing.Told -= Told;
    }

    private void Told() => Services.Post(Reload);

    internal void Say(string text)
    {
        if (closed) return;
        Status = text;
        Speak(text);
    }

    private void Reload()
    {
        if (closed) return;
        var rows = page.Devices;
        peers = [.. rows.Select(row => row.Peer)];
        string[] texts = rows.Count == 0 ? [SyncPage.NoDevice] : [.. rows.Select(row => row.Text)];
        // The same rows again would only make a screen reader repeat them.
        if (!texts.SequenceEqual(Texts)) { Texts = texts; ShowRows(); }
        ShowLines();
    }

    private SyncPeer? Selected => Row is >= 0 and var row && row < peers.Count ? peers[row] : null;

    private void ShowHere() => Joined(ShowNumber());
    private void TypeHere() => Joined(TypeNumber());

    internal void Joined(SyncPeer? peer)
    {
        Reload();
        if (peer != null) Say(SyncPage.Joined(peer));
    }

    /// <summary>Goes on with what was ticked in setup, one after the other.</summary>
    private async Task Connect()
    {
        if (connect.Contains(SyncWay.Google) && page.HasGoogle && !page.Connected(SyncWay.Google)) await Toggle(SyncWay.Google);
        if (connect.Contains(SyncWay.Dropbox) && !page.Connected(SyncWay.Dropbox)) await Toggle(SyncWay.Dropbox);
        if (!closed && connect.Contains(SyncWay.Code) && page.HasCode && !page.Connected(SyncWay.Code)) Say((Status + " " + SyncPage.CodeNext).Trim());
        if (!closed && connect.Contains(SyncWay.Wifi)) Say((Status + " " + SyncPage.WifiNext).Trim());
    }

    /// <summary>One thing at a time, and never an error box from something that ran in the background.</summary>
    private async Task Do(Func<Task> work)
    {
        if (busy) { Say(SyncPage.Busy); return; }
        busy = true;
        try { await work(); }
        catch (Exception error) { Say(Syncing.Explain(error)); }
        finally { busy = false; }
        Reload();
    }

    internal Task Forget() => Do(async () =>
    {
        if (Selected is not { } peer || !Ask(SyncPage.AskForget(peer))) return;
        Say(SyncPage.Disconnecting);
        Say(await page.Forget(peer));
    });

    internal Task Change(SyncWay way) => Do(() => Toggle(way));

    private async Task Toggle(SyncWay way)
    {
        if (!page.Connected(way)) { if (way == SyncWay.Google ? ConnectGoogle() : ConnectDropbox()) Say(SyncPage.Joined(way)); return; }
        if (!Ask(SyncPage.AskStop(way))) return;
        Say(SyncPage.Disconnecting);
        Say(await page.Stop(way));
    }

    internal Task MakeOrShowCode() => Do(async () =>
    {
        if (!page.Connected(SyncWay.Code))
        {
            Say(SyncPage.MakingCode);
            await page.MakeCode();
            if (closed) return;
            Reload();
            Say(page.JoinedCode);
        }
        ShowCode();
    });

    internal Task TypeCode() => Do(() =>
    {
        if (ConnectCode()) Say(page.JoinedCode);
        return Task.CompletedTask;
    });

    internal Task ChangeCode() => Do(async () =>
    {
        if (!Choose(SyncPage.AskNewCode, SyncPage.AskNewYes, "Cancel")) return;
        Say(SyncPage.MakingCode);
        string said = await page.ChangeCode();
        if (closed) return;
        Reload();
        Say(said);
        ShowCode();
    });

    internal Task DisconnectCode() => Do(async () =>
    {
        if (!Ask(SyncPage.AskStopCode)) return;
        bool delete = !syncing.Code.Ended && Choose(SyncPage.AskDelete, SyncPage.AskDeleteYes, SyncPage.AskDeleteNo);
        Say(SyncPage.Disconnecting);
        Say(await page.DisconnectCode(delete));
    });

    internal Task SyncNow() => Do(async () =>
    {
        Say(SyncPage.SyncingNow);
        Say(await page.SyncNow());
    });
}

/// <summary>A box that stays open while it connects, and says what went wrong.</summary>
internal sealed partial class ConnectBox
{
    private readonly CancellationTokenSource stop = new();
    private readonly Action<string> speak;
    private bool busy, closed;
    private Func<CancellationToken, Task> work = _ => Task.CompletedTask;
    private string starting = SyncPage.Connecting;
    /// <summary>Used instead of the work while that is busy.</summary>
    private Action? again;
    /// <summary>What happens as soon as the box is there.</summary>
    private Action? first;

    /// <summary>The one that was opened last, for tests.</summary>
    internal static ConnectBox? Last { get; private set; }
    internal bool IsOpen => !closed;
    internal SyncPeer? Peer { get; private set; }

    internal void Repeat(string news) { if (Status == news) speak(news); }
    internal Action OpenPage { get; private set; } = () => { };

    private void Say(string text)
    {
        if (closed) return;
        Status = text;
        speak(text);
    }

    /// <summary>What the main button does.</summary>
    internal async Task Try()
    {
        // Enter must not start it a second time.
        if (busy) { again?.Invoke(); return; }
        busy = true;
        Say(starting);
        try
        {
            await work(stop.Token);
            if (!closed) Finish();
        }
        catch (Exception error)
        {
            if (closed || stop.IsCancellationRequested) return;
            Say(Syncing.Explain(error));
            Focus();
        }
        finally { busy = false; }
    }

    private void Closing()
    {
        closed = true;
        stop.Cancel();
    }

    internal static ConnectBox ShowNumber(Syncing syncing, Action<string> speak)
    {
        var box = new ConnectBox(SyncPage.ConnectTitle, SyncPage.NumberHow, SyncPage.NumberName, null, null, speak, fixedText: true);
        box.first = () => _ = Wait();
        return box;

        async Task Wait()
        {
            box.Peer = await SyncPage.ShowNumber(syncing, (number, said) =>
            {
                if (box.closed) return;
                box.Text = number;
                if (said != null) box.Say(said);
            }, box.stop.Token);
            if (box.Peer != null && !box.closed) box.Finish();
        }
    }

    internal static ConnectBox TypeNumber(Syncing syncing, Action<string> speak)
    {
        var box = new ConnectBox(SyncPage.ConnectTitle, SyncPage.TypeHow, SyncPage.TypeName, SyncPage.Connect, null, speak);
        box.work = async c => box.Peer = await SyncPage.TypeNumber(syncing, box.Text, c);
        return box;
    }

    internal static ConnectBox TypeCode(Syncing syncing, Action<string> speak)
    {
        var box = new ConnectBox(SyncPage.CodeTypeTitle, SyncPage.CodeTypeHow, SyncPage.CodeTypeName, SyncPage.Connect, null, speak);
        box.work = c => syncing.TypeCode(box.Text, c);
        return box;
    }

    /// <summary>The code, to be typed or pasted on other devices.</summary>
    internal static ConnectBox ShowCode(SyncPage page, Action<string> copy, Action<string> speak)
    {
        var box = new ConnectBox(SyncPage.CodeShownTitle, page.CodeShownHow, SyncPage.CodeShownName, null, SyncPage.CopyCode, speak, fixedText: true) { Text = page.CodeText ?? "" };
        box.OpenPage = () => { copy(page.CodeToCopy); box.Say(SyncPage.CodeCopied); };
        return box;
    }

    internal static ConnectBox Dropbox(Syncing syncing, Func<Uri, bool> open, Action<string> speak)
    {
        var box = new ConnectBox(SyncPage.DropboxTitle, SyncPage.DropboxHow, SyncPage.CodeName, SyncPage.Connect, SyncPage.OpenDropbox, speak);
        box.OpenPage = () =>
        {
            box.Say(open(syncing.Dropbox.SignIn()) ? SyncPage.DropboxOpens : SyncPage.NoBrowser);
            box.Focus();
        };
        box.work = c => syncing.ConnectDropbox(box.Text, c);
        return box;
    }

    /// <summary>The answer comes back by itself, so nothing has to be copied.</summary>
    internal static ConnectBox Google(Syncing syncing, Func<Uri, bool> open, Action<string> speak)
    {
        var box = new ConnectBox(SyncPage.GoogleTitle, SyncPage.GoogleHow, null, SyncPage.OpenGoogle, null, speak) { starting = SyncPage.GoogleOpens };
        Uri? page = null;
        void Show(Uri address) { if (!Open(syncing, address, open)) throw new GoogleException(SyncPage.NoBrowser); }
        // The same page once more, when the first got lost.
        box.again = () => { if (page != null) try { Show(page); } catch (GoogleException error) { box.Say(error.Message); } };
        box.work = async c =>
        {
            try { await syncing.ConnectGoogle(address => { page = address; Show(address); }, c); }
            finally { page = null; }
        };
        return box;
    }
}
