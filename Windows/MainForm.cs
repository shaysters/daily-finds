using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Onj.SignedUpdater;

namespace DailyFinds;

/// <summary>What the main window works with. Tests pass stand-ins.</summary>
internal sealed record AppServices(Library Library, GenreCatalogue Genres, CountryCatalogue Countries, DayService Days, Func<Pick, LyricsChoice, CancellationToken, Task<PreviewHit?>> FindPreview,
    IPreviewPlayer Player, Startup Startup, TimeProvider Time, IUpdates Updates, Action<Uri> Open, Action<string> Copy, Func<string> Paste,
    Func<string, CancellationToken, Task<ArtistAbout?>> About, Func<Pick, LyricsChoice, CancellationToken, Task<IReadOnlyList<Pick>>> WhereToStart,
    Func<string, CancellationToken, Task>? Pages = null, Syncing? Syncing = null);

internal sealed class MainForm : AppearanceForm
{
    internal static string NewDayText => Words.Of("New picks are ready. Press Ctrl+1 to see them.");
    internal static string PlayText => Words.Of("Play prev&iew");
    internal static string StopText => Words.Of("Stop prev&iew");
    private const int TicksBetweenTries = 20;

    private readonly AppServices app;
    private readonly PickLists lists;
    private readonly CancellationTokenSource closing = new();
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 30_000 };
    private readonly ToolStripMenuItem openOn = new(Words.Of("Open o&n")), contextBuy = new(Words.Of("Suppor&t the artist"));
    private readonly ContextMenuStrip rowMenu = new();
    private DateOnly shownDate, lastToday;
    private bool working, workAgain, exiting, startHidden;
    private int ticks;
    private string? playingId, lastProblem;
    private DateOnly noticeTried, announced;
    private bool toldHidden, checkingUpdates, updateFailed, checkedAtStart, checkAgain;
    private string? held;
    private Version? offered;
    private StagedUpdate? waiting;
    private CancellationTokenSource? finding;
    private TrayIcon? tray;
    private StartDialog? starting;
    private readonly Dictionary<string, ArtistAbout> learned = [];

    internal PageTabs Pages { get; } = new() { AccessibleName = Words.Of("Views"), Dock = DockStyle.Fill };
    internal PickPage Today { get; }
    internal PickPage Finds { get; }
    internal PickPage History { get; }
    internal TextBox FindSearch { get; } = new() { AccessibleName = Words.Of("Search finds"), Width = 260 };
    internal ComboBox FindKind { get; } = new() { AccessibleName = Words.Of("Show"), DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    internal TextBox StreakLine { get; } = new() { AccessibleName = Words.Of("Listening streak"), ReadOnly = true, BorderStyle = BorderStyle.None };
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Bottom };

    // Questions go through these so tests can answer them.
    internal Func<bool> OnScreen;
    internal Func<string, bool> Ask;
    internal Func<Pick, Block?> AskBlock;
    internal Func<string, string, string?> AskNote;
    internal Func<string, string, string, (string Note, string From)?> AskSend;
    internal Action<StartDialog> ShowStart;
    internal Func<string, string, bool> ShowNotice;
    internal Func<bool> CanOffer;
    internal Func<UpdateOffer, StagedUpdate?> OfferUpdate;
    internal Action<string, string> Tell;
    internal Action<string> Speak;

    internal MainForm(AppServices app, bool startHidden = false)
    {
        this.app = app;
        lists = new(app.Library);
        this.startHidden = startHidden;
        Text = AppInfo.Name;
        ClientSize = new(780, 560);
        MinimumSize = new(560, 420);
        StartPosition = FormStartPosition.CenterScreen;
        OnScreen = () => Visible;
        // False while another window of the app is open in front.
        CanOffer = () => Visible && CanFocus;
        OfferUpdate = offer => { using var dialog = new UpdateDialog(offer, app.Updates); return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Staged : null; };
        Tell = ShowText;
        Speak = text => { if (Visible) Line.AccessibilityObject.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.ActionCompleted,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.MostRecent, text); };
        ShowNotice = (title, text) => tray?.Notify(title, text) == true;
        Ask = text => MessageBox.Show(Front, text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        AskClosing = AskHowToClose;
        AskBlock = pick => { using var dialog = new NeverAgainDialog(pick); return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Result : null; };
        AskNote = (name, note) => { using var dialog = new NoteDialog(name, note); return dialog.ShowDialog(Front) == DialogResult.OK ? dialog.Note.Text.Trim() : null; };
        AskSend = (name, note, from) => { using var dialog = new SendDialog(name, note, from); return dialog.ShowDialog(this) == DialogResult.OK ? (dialog.Note.Text.Trim(), dialog.From.Text.Trim()) : null; };
        ShowStart = dialog => dialog.ShowDialog(this);
        OpenSyncing = ShowSyncing;
        Wake = () => _ = app.Syncing?.Wake();

        FindKind.Items.AddRange([Words.Of("Everything"), Words.Of("Songs"), Words.Of("Artists"), Words.Of("Albums")]);
        FindKind.SelectedIndex = 0;
        Today = new(Words.Of("Today"), this, null);
        Finds = new(Words.Of("Finds"), this, Ui.Row(Ui.Label(Words.Of("Sear&ch:")), FindSearch, Ui.Label(Words.Of("Sho&w:")), FindKind), (Words.Of("&Edit note..."), SaveFind), (Words.Of("&Remove..."), RemoveFind), (Words.Of("Add from a frien&d..."), AddFromFriend));
        History = new(Words.Of("History"), this, StreakLine);
        Finds.List.Removed += RemoveFind;
        FindSearch.TextChanged += (_, _) => ShowFinds();
        FindKind.SelectedIndexChanged += (_, _) => ShowFinds();
        Pages.TabPages.AddRange([Today, Finds, History]);
        Pages.SelectedIndexChanged += (_, _) => { if (Page == Finds) ShowFinds(); else if (Page == History) ShowHistory(); };
        BuildMenus();
        Controls.Add(Pages);
        Controls.Add(Status);
        Controls.Add(MainMenuStrip!);
        app.Player.Stopped += worked => { playingId = null; ShowPlaying(); if (!worked) Say(Words.Of("This preview could not be played.")); };
        app.Days.DayFilled += day => { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(() => Filled(day)); } catch (InvalidOperationException) { } };
        clock.Tick += (_, _) => Tick();
        if (app.Syncing != null) app.Syncing.Received += Received;
        lastToday = app.Days.Today;
        ShowToday();
    }

    internal PickPage Page => Pages.SelectedTab as PickPage ?? Today;
    private PickEntry? Entry => (starting?.List ?? Page.List).Selected;
    // The window for where to start works with the same commands, and has its own status line.
    private TextBox Line => starting?.Status ?? Status;
    private Form Front => (Form?)starting ?? this;

    private void BuildMenus()
    {
        var file = new ToolStripMenuItem(Words.Of("&File"));
        file.DropDownItems.AddRange([
            MenuCommand.Create(Words.Of("&Add a find from a friend..."), AddFromFriend, Keys.Control | Keys.Shift | Keys.V, "Ctrl+Shift+V"), MenuCommand.Create(Words.Of("&Export finds..."), Export), MenuCommand.Create(Words.Of("&Settings..."), ShowSettings, Keys.Control | Keys.Oemcomma, Words.Of("Ctrl+Comma")), MenuCommand.Create(Words.Of("S&ync with other devices..."), () => OpenSyncing([])),
            new ToolStripSeparator(), MenuCommand.Create(Words.Of("E&xit"), Exit)]);
        var pick = new ToolStripMenuItem(Words.Of("&Pick"));
        pick.DropDownItems.AddRange(PickCommands(true));
        pick.DropDownOpening += (_, _) => FillPlatforms(openOn);
        FillPlatforms(openOn);
        pick.DropDownItems.Insert(2, openOn);
        pick.DropDownItems.Insert(3, MenuCommand.Create(Words.Of("Suppor&t the artist..."), Buy, Keys.Control | Keys.U, "Ctrl+U"));
        var view = new ToolStripMenuItem(Words.Of("&View"));
        view.DropDownItems.AddRange([
            MenuCommand.Create(Words.Of("&Today"), GoToday, Keys.Control | Keys.D1, "Ctrl+1"), MenuCommand.Create(Words.Of("&Finds"), () => Go(Finds), Keys.Control | Keys.D2, "Ctrl+2"),
            MenuCommand.Create(Words.Of("&History"), () => Go(History), Keys.Control | Keys.D3, "Ctrl+3"),
            MenuCommand.Create(Words.Of("&Your music journey..."), ShowJourney, Keys.Control | Keys.D4, "Ctrl+4"),
            MenuCommand.Create(Words.Of("&Search finds"), () => { Go(Finds); FindSearch.Focus(); FindSearch.SelectAll(); }, Keys.Control | Keys.F)]);
        var help = new ToolStripMenuItem(Words.Of("&Help"));
        help.DropDownItems.AddRange([MenuCommand.Create(Words.Of("&Keyboard commands"), () => ShowText(Words.Of("Keyboard commands"), KeyboardHelp)), MenuCommand.Create(Words.Of("&Check for updates..."), () => _ = CheckForUpdates(Asked.ByUser)), MenuCommand.Create("&" + WhatsNew.Title, () => ShowText(WhatsNew.Title, WhatsNew.Now("", Version.Parse(AppInfo.Version)))), MenuCommand.Create("&" + AppInfo.DonateText, Donate), MenuCommand.Create(Words.Of("&About"), () => ShowText(Words.Of("About Daily Finds"), AppInfo.About))]);
        MainMenuStrip = new MenuStrip { Items = { file, pick, view, help } };

        rowMenu.Items.AddRange(PickCommands(false));
        var contextOpenOn = new ToolStripMenuItem(Words.Of("Open o&n"));
        FillPlatforms(contextOpenOn);
        rowMenu.Items.Insert(2, contextOpenOn);
        rowMenu.Items.Insert(3, contextBuy);
        FillBuying();
        rowMenu.Opening += (_, e) => { FillPlatforms(contextOpenOn); FillBuying(); e.Cancel = Entry?.Pick == null; };
        foreach (var page in new[] { Today, Finds, History }) page.List.ContextMenuStrip = rowMenu;
    }

    // The keys work through the menu bar. The context menu only shows them.
    private ToolStripItem[] PickCommands(bool keys)
    {
        ToolStripMenuItem Item(string text, Action run, Keys key, string display) => MenuCommand.Create(text, run, keys ? key : Keys.None, display);
        return
        [
            Item(Words.Of("&Play or stop preview"), TogglePreview, Keys.None, "Enter"), Item(Words.Of("&Open"), OpenDefault, Keys.Control | Keys.O, "Ctrl+O"),
            Item(FullText, OpenFull, Keys.Control | Keys.P, "Ctrl+P"),
            Item(Words.Of("&Save to Finds, or edit note..."), SaveFind, Keys.Control | Keys.S, "Ctrl+S"),
            Item(Words.Of("Never &again..."), NeverAgain, Keys.Control | Keys.B, "Ctrl+B"), Item(Words.Of("S&hare, copy as text"), Share, Keys.Control | Keys.Shift | Keys.C, "Ctrl+Shift+C"),
            Item(Words.Of("Sen&d to a friend..."), Send, Keys.Control | Keys.Shift | Keys.F, "Ctrl+Shift+F"), Item(Words.Of("&Where to start with this artist..."), WhereToStart, Keys.Control | Keys.T, "Ctrl+T")
        ];
    }

    internal void FillPlatforms(ToolStripMenuItem menu)
    {
        menu.DropDownItems.Clear();
        foreach (string platform in app.Library.Choices.Platforms)
            menu.DropDownItems.Add(MenuCommand.Create(Entry?.Pick is { } pick ? Platforms.For(platform, Linked(pick)).Label : platform, () => Open(platform)));
        if (Entry?.Pick is not { } chosen) return;
        foreach (var link in Platforms.Others(app.Library.Choices, Linked(chosen), PagesOf(chosen)))
            menu.DropDownItems.Add(MenuCommand.Create(link.Label.Replace("&", "&&"), () => OpenLink(link, lists.OpenedText(link))));
    }

    internal static string KeyboardHelp => string.Join("\n", new[]
    {
        Words.Of("Enter: play or stop a preview of the selected pick"),
        Words.Of("Escape: stop the preview"),
        Words.Of("Ctrl+O: open the pick on your platform"),
        Words.Of("Ctrl+P: go to the full song or album, on the exact page if one is known"),
        Words.Of("Ctrl+U: support the artist by buying their music, with a choice of shops"),
        Words.Of("Ctrl+S: save the pick to Finds, or edit its note"),
        Words.Of("Ctrl+B: never again"),
        Words.Of("Ctrl+T: where to start with this artist, with their best-known songs and albums"),
        Words.Of("Ctrl+Shift+C: copy the pick as text, to share"),
        Words.Of("Ctrl+Shift+F: send the pick to a friend"),
        Words.Of("Ctrl+Shift+V: add a find a friend sent you, after copying their message"),
        Words.Of("Ctrl+1: Today"),
        Words.Of("Ctrl+2: Finds"),
        Words.Of("Ctrl+3: History"),
        Words.Of("Ctrl+4: your music journey"),
        Words.Of("Ctrl+F: search your finds"),
        Words.Of("Delete: remove the selected find"),
        Words.Of("Ctrl+Comma: Settings"),
        Words.Of("Alt+F4: close the window. With the daily notification on, you choose whether the app keeps running. Exit in the File menu always closes it fully"),
        Words.Of("Shift+F10 or the Applications key: menu for the selected pick")
    });

    /// <summary>What can be chosen in Settings.</summary>
    internal IReadOnlyList<Language> Languages = [Language.English];

    /// <summary>What an update changed. It waits until the window is there, and is told once.</summary>
    internal string? News;

    /// <summary>What was ticked in setup, to be connected before the first picks are looked for.</summary>
    internal IReadOnlyList<SyncWay> FirstSync = [];

    // Tests answer these.
    internal Action<IReadOnlyList<SyncWay>> OpenSyncing;
    internal Action Wake;

    internal void ShowNews()
    {
        if (News is not { } text || !OnScreen()) return;
        News = null;
        Tell(WhatsNew.Title, text);
    }

    internal void ShowText(string title, string text)
    {
        using var dialog = new TextDialog(title, text.ReplaceLineEndings());
        // Only text, so syncing goes on. Another window under it may still save something.
        bool before = harmless;
        harmless = Free;
        try { dialog.ShowDialog(this); }
        finally { harmless = before; }
    }

    // ---- New versions ----

    internal enum Asked { ByUser, AtStart, Daily }

    internal async Task CheckForUpdates(Asked asked)
    {
        bool byUser = asked == Asked.ByUser;
        var choices = app.Library.Choices;
        if (!byUser && !choices.CheckUpdates) return;
        if (!app.Updates.Available) { if (byUser) Say(Words.Of("Updates will work once Daily Finds has been published.")); return; }
        if (checkingUpdates) { if (byUser) Say(Words.Of("Already checking for updates.")); return; }
        if (waiting != null) { if (byUser) Say(WaitingText); return; }
        checkingUpdates = true;
        try
        {
            if (byUser) Say(Words.Of("Checking for updates."));
            checkAgain = !byUser;
            var offer = await app.Updates.Check(closing.Token);
            checkAgain = false;
            if (IsDisposed) return;
            if (offer == null) { if (byUser) Say(Words.Of("You have the newest version, {version}.", AppInfo.Version)); return; }
            if (!byUser && choices.InstallUpdates && !updateFailed)
            {
                var staged = await app.Updates.Download(offer, null, closing.Token);
                // It may have been turned off since.
                if (IsDisposed || !app.Library.Choices.InstallUpdates) return;
                waiting = staged;
                if (OnScreen()) Say(WaitingText);
                return;
            }
            if (!byUser && offered == offer.Version) return;
            offered = offer.Version;
            string title = Words.Of("Version {version} is available", offer.Version.ToString(3)), how = Words.Of("To get it, choose Check for updates in the Help menu.");
            if (asked != Asked.Daily && CanOffer()) { if (OfferUpdate(offer) is { } staged) Install(staged, Reopen.Normal); }
            else if (OnScreen()) Announce(title + ". " + how);
            else { newestNotice = false; ShowNotice(title, how); }
        }
        catch (Exception error) { if (byUser && !IsDisposed) Say(AppUpdate.Explain(error)); }
        finally { checkingUpdates = false; }
    }

    private string WaitingText => Words.Of("Version {version} is ready. It will be installed after you close the window.", waiting!.Version.ToString(3));

    private void Install(StagedUpdate staged, Reopen reopen)
    {
        waiting = null;
        try { app.Updates.Start(staged, reopen); }
        catch (Exception error) when (error is Win32Exception or IOException or InvalidOperationException) { updateFailed = true; Say(AppUpdate.Explain(error)); return; }
        if (reopen != Reopen.No) Exit();
    }

    internal void TellUpdateResult(UpdateResult? result)
    {
        if (result == null) return;
        if (result.Problem == null) 
        {
            string done = Words.Of("Daily Finds has been updated to version {version}.", result.Version);
            if (OnScreen()) Say(done); else Status.Text = held = done;
            return;
        }
        // Trying again by itself could go wrong at every start.
        updateFailed = true;
        string text = Words.Of("Version {version} could not be installed.", result.Version) + " " + result.Problem + " " + Words.Of("You still have version {version}, and nothing was lost. To try again, choose Check for updates in the Help menu.", AppInfo.Version);
        newestNotice = false;
        if (startHidden) ShowNotice(Words.Of("The update did not work"), text); else Tell(Words.Of("The update did not work"), text);
    }

    // ---- Keeping the days up to date ----

    /// <summary>Starts finding music. Kept apart from opening the window so tests never go online.</summary>
    internal void Start()
    {
        _ = Handle;
        UpdateTray();
        clock.Start();
        _ = SyncThenWork();
        if (startHidden) CheckAtStart();
        LearnToday();
        if (app.Library.DamagedFiles.Count > 0) BeginInvoke(() => ShowText(Words.Of("Some saved files could not be read"), DamageText(app.Library)));
    }

    /// <summary>Another device may have today's picks already, so it is asked before new ones are looked for.</summary>
    private async Task SyncThenWork()
    {
        if (app.Syncing is { } syncing)
        {
            var first = syncing.Start();
            if (FirstSync.Count > 0)
            {
                askingOthers = true;
                // The window has to be there first.
                await Task.Yield();
                try { if (!IsDisposed) OpenSyncing(FirstSync); }
                finally { askingOthers = false; }
            }
            else if (syncing.Any && app.Library.Day(app.Days.Today) == null)
            {
                askingOthers = true;
                await Task.WhenAny(first, Task.Delay(TimeSpan.FromSeconds(8)));
                askingOthers = false;
            }
            if (IsDisposed) return;
        }
        await Work();
    }

    /// <summary>For syncing, which works in the background and saves here.</summary>
    internal async Task OnWindow(Action work, bool whenFree)
    {
        while (true)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            closing.Token.ThrowIfCancellationRequested();
            try
            {
                BeginInvoke(() =>
                {
                    try { if (whenFree && !Free) { done.TrySetResult(false); return; } work(); done.TrySetResult(true); }
                    catch (Exception error) { done.TrySetException(error); }
                });
            }
            catch (InvalidOperationException) { throw new OperationCanceledException(); }
            if (await done.Task.WaitAsync(closing.Token).ConfigureAwait(false)) return;
            await Task.Delay(500, closing.Token).ConfigureAwait(false);
        }
    }

    // A window such as Settings saves what it showed when it was opened. The one for syncing does not.
    private bool Free => harmless || IsWindowEnabled(Handle);
    private bool harmless, sent, askingOthers;
    private int sending;

    private void Received(bool today)
    {
        if (IsDisposed) return;
        if (today && app.Library.Day(shownDate) is { } day) { Today.ShowRows(Rows(day, day.Date)); LearnToday(); }
        else if (today) ShowToday();
        if (Page == Finds) ShowFinds(); else if (Page == History) ShowHistory();
        lastProblem = null;
        WorkIfStarted();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Wake();
    }

    private void ShowSyncing(IReadOnlyList<SyncWay> connect)
    {
        if (app.Syncing == null) return;
        using var dialog = new SyncDialog(app.Syncing, app.Open, app.Time, connect);
        harmless = true;
        try { dialog.ShowDialog(this); }
        finally { harmless = false; }
    }

    /// <summary>Sends the last changes before the app closes, for a few seconds at most.</summary>
    private async Task SendAndClose()
    {
        sent = true;
        int mine = ++sending;
        Hide();
        await Task.WhenAny(app.Syncing!.Now(false), Task.Delay(TimeSpan.FromSeconds(6)));
        // Someone may have opened it again in the meantime.
        if (!IsDisposed && sent && mine == sending) { exiting = true; Close(); }
    }

    internal static string DamageText(Library library) =>
        string.Join("\n\n", Words.Of("These files could not be read: {files}.", string.Join(", ", library.DamagedFiles)), Words.Of("They were left exactly as they are, and nothing new will be saved to them. They are in this folder:") + "\n" + library.Folder,
            Words.Of("If you have a backup, close Daily Finds and put it there. To start fresh, move the damaged file somewhere else."));

    internal async Task Work()
    {
        if (working) { workAgain = true; return; }
        working = true;
        try
        {
            do
            {
                workAgain = false;
                string? problem = await Task.Run(async () =>
                {
                    var today = await app.Days.GetToday(closing.Token);
                    string? missing = today.Day == null ? today.Problem : await app.Days.FillMissing(closing.Token);
                    if (today.Day == null) return missing;
                    await app.Days.FillMissedDays(closing.Token);
                    await app.Days.PrepareTomorrow(closing.Token);
                    return missing;
                });
                Report(problem);
            } while (workAgain);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Report(error is SourceException ? Picker.CannotReach : Words.Of("Something could not be saved.") + " " + error.Message);
        }
        catch (Exception) { Report(Words.Of("Something went wrong while finding music. Daily Finds will try again.")); }
        finally { working = false; }
    }

    /// <summary>Says a problem once, not every time a retry meets it again.</summary>
    internal void Report(string? problem)
    {
        if (IsDisposed || problem == lastProblem) return;
        lastProblem = problem;
        if (problem != null) Say(problem);
    }

    internal void Tick()
    {
        // It is closing, and only sends the last changes.
        if (sent) return;
        // Windows remembers the time zone it first saw, also after a flight.
        TimeZoneInfo.ClearCachedData();
        bool newDay = app.Days.Today != lastToday;
        if (newDay)
        {
            lastToday = app.Days.Today;
            if (!OnScreen()) ShowToday();
        }
        bool turn = ++ticks % TicksBetweenTries == 0;
        if (newDay || turn) WorkIfStarted();
        // The first check can come before the Wi-Fi does.
        if (newDay && clock.Enabled || turn && checkAgain) _ = CheckForUpdates(Asked.Daily);
        AnnounceNewDay();
        Notice();
        if (waiting != null && !OnScreen()) Install(waiting, Reopen.Hidden);
    }

    /// <summary>Says once that a new day can be opened, when its picks are there or the search for them has ended.</summary>
    private void AnnounceNewDay()
    {
        var today = app.Days.Today;
        if (today <= shownDate || today == announced || !OnScreen()) return;
        DayPicks? day = null;
        if (Saving.Quietly(() => day = app.Days.Ready()) is { } trouble) { Report(trouble); return; }
        if (day?.Date != today || day.Missing().Any() && working) return;
        announced = today;
        Announce(NewDayText);
    }

    internal void Filled(DayPicks day)
    {
        if (IsDisposed) return;
        AnnounceNewDay();
        if (day.Date != shownDate) return;
        bool wasWaiting = Today.List.Entries.Any(entry => entry.Pick == null && !entry.OnThisDay);
        Today.ShowRows(Rows(day, day.Date));
        LearnToday();
        if (wasWaiting && !day.Missing().Any()) Announce(Words.Of("All of today's picks are here."));
    }

    internal void ShowToday()
    {
        DayPicks? day = null;
        string? trouble = Saving.Quietly(() => day = app.Days.Ready());
        shownDate = day?.Date ?? app.Days.Today;
        Today.ShowRows(Rows(day, shownDate), startAtTop: true);
        LearnToday();
        if (trouble != null) Report(trouble);
    }

    private PickEntry[] Rows(DayPicks? day, DateOnly date) => [.. lists.Today(day, date)];

    // ---- Views ----

    private void Go(PickPage page)
    {
        Pages.SelectedTab = page;
        page.List.Focus();
    }

    internal void GoToday()
    {
        if (app.Days.Today != shownDate) ShowToday();
        if (Status.Text == NewDayText) Status.Text = "";
        Go(Today);
    }

    internal void ShowFinds() =>
        Finds.ShowRows(lists.Finds(FindSearch.Text, FindKind.SelectedIndex <= 0 ? null : (PickKind)(FindKind.SelectedIndex - 1), Words.Of("Nothing is saved yet. Press Ctrl+S on a pick to save it.")));

    internal void ShowHistory()
    {
        StreakLine.Visible = app.Library.Choices.ShowStreak;
        StreakLine.Text = lists.StreakText(app.Days.Today);
        History.ShowRows(lists.History(app.Days.Today, shownDate));
    }

    /// <summary>Puts a message in the status line and has a screen reader say it.</summary>
    internal void Say(string text)
    {
        Line.Text = text;
        Speak(text);
    }

    /// <summary>For news, which must still be there after the window for where to start closes.</summary>
    private void Announce(string text)
    {
        Status.Text = text;
        Say(text);
    }

    /// <summary>Says what came up before the window could be heard.</summary>
    internal void SayHeld()
    {
        if (held is { } text) { held = null; Say(text); }
    }

    // ---- What can be done with a pick ----

    private Pick? Chosen()
    {
        if (Entry?.Pick is { } pick) return pick;
        Say(Entry == null || Page != Today ? Words.Of("Nothing is selected.") : Words.Of("This one has not been found yet."));
        return null;
    }

    private void Listened(PickEntry entry)
    {
        if (starting == null && !entry.OnThisDay && entry.Date == app.Days.Today && Page != Finds) Report(Saving.Quietly(() => app.Library.MarkActive(entry.Date)));
    }

    internal async void TogglePreview() => await Preview();

    private string? fullOffered, noPreview, playingText;

    /// <summary>A warning that came after the music was shown. It is put in the lists, and said when it is about the pick someone is on.</summary>
    private void Warn()
    {
        string? before = Entry?.Text;
        if (app.Library.Day(shownDate) is { } day) Today.ShowRows(Rows(day, shownDate));
        if (Page == Finds) ShowFinds();
        if (Page == History) ShowHistory();
        if (Entry is { Pick: { } pick } entry && entry.Text != before && AiMusic.Label(AiMusic.Of(pick, app.Library)) is { } warning) Say($"{pick.ArtistName}: {warning}.");
    }

    internal async Task Preview()
    {
        if (Entry is not { } entry || Chosen() is not { } pick) return;
        if (fullOffered == pick.Id && Line.Text == noPreview) { OpenFull(); return; }
        bool same = playingId == pick.Id;
        StopPreview();
        if (same) return;
        var search = finding = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        playingId = pick.Id;
        Line.Text = ShareText.Looking(pick);
        ShowPlaying();
        _ = StillLooking(pick, search.Token);
        try
        {
            var hit = await app.FindPreview(pick, app.Library.Choices.Lyrics, search.Token);
            if (search.IsCancellationRequested) return;
            if (hit == null) { playingId = null; fullOffered = pick.Id; Say(noPreview = lists.NoPreview(pick)); return; }
            await app.Player.Play(hit.Audio, search.Token);
            playingId = pick.Id;
            // The song's own name is already known, so only say what an artist or album is playing.
            playingText = Words.Of("Playing {title}", hit.Title);
            if (pick.Kind == PickKind.Song) Line.Text = playingText;
            else Say(playingText);
            Listened(entry);
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested) { }
        catch (Exception)
        {
            playingId = null;
            Say(Words.Of("The preview could not be reached. Try again in a moment."));
        }
        finally { ShowPlaying(); }
    }

    /// <summary>A look in every alphabet can take a while, and silence would sound as if nothing happened.</summary>
    internal TimeSpan QuietFor = TimeSpan.FromSeconds(4);

    private async Task StillLooking(Pick pick, CancellationToken c)
    {
        try { await Task.Delay(QuietFor, c); }
        catch (OperationCanceledException) { return; }
        if (!IsDisposed && !c.IsCancellationRequested && ShareText.IsLooking(Line.Text)) Speak(ShareText.StillLooking(pick));
    }

    internal bool StopIfPlaying()
    {
        if (playingId == null) return false;
        StopPreview();
        return true;
    }

    private void StopPreview()
    {
        finding?.Cancel();
        finding = null;
        app.Player.Stop();
        playingId = null;
        foreach (var line in new[] { Status, Line }) if (ShareText.IsLooking(line.Text)) line.Text = "";
        ShowPlaying();
    }

    private void ShowPlaying()
    {
        if (IsDisposed) return;
        foreach (var page in new[] { Today, Finds, History }) page.Play.Text = playingId != null ? StopText : PlayText;
        if (starting != null) starting.Play.Text = playingId != null ? StopText : PlayText;
        if (!app.Player.Playing && Line.Text != "" && Line.Text == playingText) Line.Text = "";
    }

    internal ContextMenuStrip BuyMenu { get; } = new() { AccessibleName = Words.Of("Support the artist") };

    /// <summary>The shops for the selected pick, in the menu of the pick and the one Ctrl+U opens.</summary>
    internal void FillBuying()
    {
        foreach (var items in new[] { contextBuy.DropDownItems, BuyMenu.Items })
        {
            items.Clear();
            if (Entry?.Pick is not { } pick) { items.Add(new ToolStripMenuItem(Words.Of("Nothing here yet")) { Enabled = false }); continue; }
            foreach (var link in Shops.For(pick, PagesOf(pick))) items.Add(MenuCommand.Create(link.Label.Replace("&", "&&"), () => OpenLink(link, link.Opened)));
        }
    }

    internal void Buy()
    {
        if (Chosen() == null) return;
        FillBuying();
        BuyMenu.Show(starting?.List ?? Page.List, new Point(20, 20));
        BuyMenu.Items[0].Select();
    }

    private Pick Linked(Pick pick) => lists.Linked(pick);
    private ArtistMore? PagesOf(Pick pick) => lists.Pages(pick);

    private void Donate()
    {
        try { app.Open(AppInfo.Donate); Status.Text = AppInfo.DonateOpened; }
        catch (Exception) { Status.Text = Words.Of("The donation page could not be opened. It is {address}", AppInfo.Donate.AbsoluteUri); }
    }

    private void OpenLink(PlatformLink link, string said)
    {
        if (Entry is not { } entry) return;
        try
        {
            app.Open(link.Address);
            Line.Text = said;
            Listened(entry);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { Say(Words.Of("Windows could not open your browser.")); }
    }

    internal static string FullText => Words.Of("Fu&ll song or album");

    /// <summary>Goes to the whole song, album or artist, on the exact page if one is known anywhere.</summary>
    internal void OpenFull() { if (Chosen() is { } pick) Open(Platforms.Full(app.Library.Choices, Linked(pick))); }

    internal void OpenDefault() => Open(app.Library.Choices.DefaultPlatform);

    private void Open(string platform)
    {
        if (Entry is not { } entry || Chosen() is not { } pick) return;
        var link = Platforms.For(platform, Linked(pick));
        try
        {
            app.Open(link.Address);
            Line.Text = link.Opened;
            Listened(entry);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { Say(Words.Of("Windows could not open your browser.")); }
    }

    internal void SaveFind()
    {
        if (Chosen() is not { } pick) return;
        if (AskNote(Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName), app.Library.Find(pick)?.Note ?? "") is not { } note) return;
        bool added = false;
        if (!Saving.Try(Front, () => added = app.Library.Keep(pick, Entry!.Date, note))) return;
        if (Page == Finds) ShowFinds();
        Say(added ? Words.Of("Saved to Finds.") : Words.Of("Note saved."));
    }

    internal void RemoveFind()
    {
        if (Page != Finds || Entry?.Find is not { } find) return;
        if (!Ask(Words.Of("Remove {name} from your finds?", Picker.NameOf(find.Pick.Kind, find.Pick.Title, find.Pick.ArtistName)))) return;
        if (!Saving.Try(this, () => app.Library.Remove(find.Pick))) return;
        ShowFinds();
        Finds.List.Focus();
        Say(Words.Of("Removed."));
    }

    internal void NeverAgain()
    {
        if (Chosen() is not { } pick) return;
        if (pick is { Kind: PickKind.Artist, ArtistIds.Count: 0, GenreId: "" }) { Say(Words.Of("There is not enough to go on here, so this artist cannot be kept away.")); return; }
        if (AskBlock(pick) is not { } block) return;
        if (!Saving.Try(this, () => app.Library.Never(block))) return;
        Say(Words.Of("Never again, from your next new picks: {name}. You can undo this in Settings.", block.Name));
        WorkIfStarted();
    }

    internal void Share()
    {
        if (Chosen() is not { } pick) return;
        try { app.Copy(ShareText.For(pick, Platforms.Sharing(app.Library.Choices.DefaultPlatform, Linked(pick)))); Say(Words.Of("Copied.")); }
        catch (System.Runtime.InteropServices.ExternalException) { Say(Words.Of("Another program is using the clipboard. Try again.")); }
    }

    /// <summary>Copies one message that anyone can read, and that a friend's copy of the app can add to Finds.</summary>
    internal void Send()
    {
        if (Chosen() is not { } pick) return;
        string note = Entry!.Find is { From: null } find ? find.Note : app.Library.OwnNote(pick);
        if (AskSend(Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName), note, app.Library.Choices.SenderName) is not { } answer) return;
        if (answer.From != app.Library.Choices.SenderName) Report(Saving.Quietly(() => app.Library.SaveChoices(app.Library.Choices with { SenderName = answer.From })));
        try { app.Copy(FindMessage.Write(pick, answer.Note, answer.From, Platforms.Sharing(app.Library.Choices.DefaultPlatform, Linked(pick)))); Say(Words.Of("Copied. Paste it into a text, email or chat to your friend.")); }
        catch (System.Runtime.InteropServices.ExternalException) { Say(Words.Of("Another program is using the clipboard. Try again.")); }
    }

    internal void AddFromFriend()
    {
        string text;
        try { text = app.Paste(); }
        catch (System.Runtime.InteropServices.ExternalException) { Say(Words.Of("Another program is using the clipboard. Try again.")); return; }
        if (FindMessage.Read(text, app.Genres, app.Countries) is not { } got) { Tell(Words.Of("Add a find from a friend"), Words.Of("No find was found in what you copied. Copy your friend's whole message, down to its last line, and then choose this again.")); return; }
        string name = Picker.NameOf(got.Pick.Kind, got.Pick.Title, got.Pick.ArtistName), from = got.From == "" ? Words.Of("a friend") : got.From;
        if (app.Library.HasFind(got.Pick)) { Say(Words.Of("{name} is already in your finds.", name)); return; }
        if (!Ask(Words.Of("Add this to your finds?") + "\n\n" + ShareText.Line(got.Pick) + "\n" + (got.Note == "" ? Words.Of("From {name}", from) : Words.Of("From {name}, who says: {note}", from, got.Note)))) return;
        if (!Saving.Try(this, () => app.Library.SaveFinds(app.Library.Finds.Append(new(got.Pick, app.Days.Today, got.Note, from))))) return;
        if (Page == Finds) ShowFinds();
        Say(Words.Of("Added to Finds: {name}, from {friend}.", name, from));
    }

    private void ShowJourney() => ShowText(Words.Of("Your music journey"), Journey.Text(app.Library, app.Genres, app.Days.Today));

    // ---- About artists ----

    /// <summary>The line about an artist for the details, once it is known.</summary>
    internal string? AboutText(Pick pick) => pick.ArtistIds.Count > 0 && (app.Library.Artist(pick.ArtistIds[0]) ?? learned.GetValueOrDefault(pick.ArtistIds[0])) is { } about ? about.Line(pick) : null;

    /// <summary>Looks up the artist of a pick the user stays on. Kept to a started app so tests never go online.</summary>
    internal async void Reading(Pick pick)
    {
        if (!clock.Enabled) return;
        await Task.Delay(600);
        if (!IsDisposed && Page.List.Selected?.Pick == pick) await Learn([pick]);
    }

    private void LearnToday() { if (clock.Enabled) _ = Learn([.. Today.List.Entries.Select(entry => entry.Pick).OfType<Pick>()]); }

    internal async Task Learn(IReadOnlyList<Pick> picks)
    {
        foreach (var pick in picks.Where(pick => pick.ArtistIds.Count > 0))
        {
            try { if (await app.About(pick.ArtistIds[0], closing.Token) is { } about) learned[about.Id] = about; }
            catch (SourceException) { continue; }
            catch (OperationCanceledException) { return; }
            if (IsDisposed) return;
            foreach (var page in new[] { Today, Finds, History }) page.ShowDetails();
        }
        // Then their pages elsewhere, for the menus. This service is slow, so it never holds up the details.
        foreach (string id in picks.SelectMany(pick => pick.ArtistIds.Take(3)).Distinct())
        {
            if (app.Pages == null) return;
            var before = app.Library.Pages(id)?.Ai;
            try { await app.Pages(id, closing.Token); }
            catch (SourceException) { }
            catch (OperationCanceledException) { return; }
            if (IsDisposed) return;
            if (app.Library.Pages(id)?.Ai is { } now && now != AiLevel.None && now != before) Warn();
        }
    }

    internal void WhereToStart()
    {
        if (starting != null || Chosen() is not { } pick) return;
        StopPreview();
        string name = pick.MainArtist ?? pick.ArtistName;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        using var dialog = starting = new StartDialog(name, this);
        try
        {
            _ = Look();
            ShowStart(dialog);
        }
        finally
        {
            stop.Cancel();
            StopPreview();
            starting = null;
        }

        async Task Look()
        {
            string? trouble = null;
            IReadOnlyList<Pick> found = [];
            try { found = await app.WhereToStart(pick, app.Library.Choices.Lyrics, stop.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception) { trouble = Words.Of("This could not be looked up right now. Close this window and try again in a moment."); }
            if (stop.IsCancellationRequested || dialog.IsDisposed) return;
            dialog.List.ShowRows(found.Count > 0 ? [.. found.Select(row => new PickEntry($"{ShareText.KindName(row.Kind)}: {row.Title}", app.Days.Today, row))] : [new(trouble ?? Words.Of("Nothing certain was found for {name}. This comes from Deezer, which does not have everyone.", name), default, null)], startAtTop: true);
            if (found.Count > 0) Say(Words.Of("Songs: {songs}. Albums: {albums}. Enter plays a preview.", found.Count(row => row.Kind == PickKind.Song), found.Count(row => row.Kind == PickKind.Album)));
        }
    }

    private void Export()
    {
        if (app.Library.Finds.Count == 0) { Say(Words.Of("There are no finds to export yet.")); return; }
        using var dialog = new SaveFileDialog { Filter = Words.Of("Text file") + " (*.txt)|*.txt|" + Words.Of("Spreadsheet, CSV") + " (*.csv)|*.csv", FileName = Words.Of("My finds"), AddExtension = true, RestoreDirectory = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var (path, csv) = ExportTarget(dialog.FileName, dialog.FilterIndex);
        if (path != dialog.FileName && File.Exists(path) && !Ask(Words.Of("{file} already exists. Write over it?", Path.GetFileName(path)))) return;
        if (Saving.Try(this, () => File.WriteAllText(path, csv ? FindsExport.Csv(app.Library.Finds) : FindsExport.Text(app.Library.Finds), new UTF8Encoding(true)))) Say(Words.Of("Exported."));
    }

    /// <summary>The extension decides the kind of file. A name with other dots in it, such as a date, gets the one that was chosen.</summary>
    internal static (string Path, bool Csv) ExportTarget(string name, int filter)
    {
        bool csv = name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        if (csv || name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return (name, csv);
        return filter == 2 ? (name + ".csv", true) : (name + ".txt", false);
    }

    // ---- Settings, notification and the notification area ----

    private void ShowSettings()
    {
        var blocks = app.Library.Blocks;
        using var dialog = new SettingsDialog(app.Library.Choices, app.Genres, app.Countries, false, () => { using var blocked = new BlockedDialog(app.Library); blocked.ShowDialog(ActiveForm); }, Languages, DailyFinds.Languages.Chosen(app.Library.Folder, Languages));
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            Apply(dialog.Result);
            ChooseLanguage(dialog.LanguageResult);
        }
        else
        {
            if (!blocks.SequenceEqual(app.Library.Blocks)) lastProblem = null;
            WorkIfStarted();
        }
    }

    internal void ChooseLanguage(Language chosen)
    {
        if (chosen.Code == (DailyFinds.Languages.Chosen(app.Library.Folder, Languages) ?? Language.English).Code) return;
        if (Saving.Try(this, () => DailyFinds.Languages.Choose(app.Library.Folder, chosen))) Say(Words.Of("Settings saved.") + " " + Words.Of("The language changes the next time Daily Finds starts. To close it fully, choose Exit in the File menu."));
    }

    internal void Apply(Choices next)
    {
        bool startedBefore = app.Library.Choices.StartWithWindows;
        if (!Saving.Try(this, () => DailyNotice.Save(app.Library, next, app.Time.GetLocalNow()))) return;
        if (!next.InstallUpdates) waiting = null;
        // A problem that is still there with the new choices is worth hearing again.
        lastProblem = null;
        bool started = app.Startup.Set(next.StartWithWindows, startedBefore);
        UpdateTray();
        if (Page == History) ShowHistory();
        Say(started ? Words.Of("Settings saved.") + " " + SettingsDialog.StartsNext : Words.Of("Settings saved, but Windows did not allow starting with Windows."));
        WorkIfStarted();
    }

    internal void WorkIfStarted() { if (clock.Enabled && !askingOthers) _ = Work(); }

    private void Notice()
    {
        var choices = app.Library.Choices;
        if (!choices.Notify || noticeTried == app.Days.Today || !DailyNotice.Due(app.Days.Today, app.Library.LastNotice)) return;
        DayPicks? day = null;
        if (Saving.Quietly(() => day = app.Days.Ready()) is { } trouble) { noticeTried = app.Days.Today; Report(trouble); return; }
        if (day?.Date != app.Days.Today || day.Missing().Any() && working) return;
        if (!ShowNotice(Words.Of("Today's picks"), DailyNotice.Text(day))) return;
        noticeTried = day.Date;
        newestNotice = true;
        Report(Saving.Quietly(() => app.Library.SaveNotice(day.Date)));
    }

    /// <summary>Whether the app starts hidden, with an icon in the notification area to open it.</summary>
    internal static bool StaysInTray(Choices choices) => choices.Notify || choices.StartWithWindows;

    private void UpdateTray()
    {
        bool wanted = StaysInTray(app.Library.Choices);
        if (wanted == (tray != null)) return;
        tray?.Dispose();
        tray = null;
        if (!wanted) { if (!Visible) RestoreFromTray(); return; }
        var menu = new ContextMenuStrip();
        menu.Items.Add(MenuCommand.Create(Words.Of("&Open Daily Finds"), RestoreFromTray));
        menu.Items.Add(MenuCommand.Create(Words.Of("E&xit"), Exit));
        tray = new(Handle, Icon ?? SystemIcons.Application, menu, RestoreFromTray, () => { RestoreFromTray(); ShowNewest(); });
        // Without its icon, a hidden window could never be opened.
        if (startHidden && !tray.IsAvailable) RestoreFromTray();
    }

    internal bool HasTray => tray?.IsAvailable == true;
    // Whether the window is hidden in the notification area, and whether the question about closing is open.
    private bool away, asking;

    /// <summary>Only someone closing the window has a choice. Exit and Windows shutting down always close the app, and so does
    /// something outside that tells the hidden app to close, such as an installer.</summary>
    private bool MayStay(CloseReason reason) => reason == CloseReason.UserClosing && !exiting && !away && !startHidden && HasTray;

    /// <returns>True when the app closes, false when it goes to the notification area, or null when the window stays open.</returns>
    internal bool? Closes(CloseReason reason)
    {
        if (!MayStay(reason)) return true;
        if (asking) return null;
        return HowToClose(app.Library.Choices) switch { OnClose.Quit => true, OnClose.KeepRunning => false, _ => null };
    }

    private OnClose? HowToClose(Choices choices) => DailyFinds.Closing.Decide(choices, () =>
    {
        // It would play over the question.
        StopPreview();
        // A question that belongs to a minimized window can stay out of sight.
        if (Visible && WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        (OnClose Answer, bool Remember)? answer;
        asking = true;
        try { answer = AskClosing(); }
        finally { asking = false; }
        // Whoever just chose this needs no notification about it.
        if (answer?.Answer == OnClose.KeepRunning) toldHidden = true;
        return answer;
    }, next => Saving.Try(this, () => app.Library.SaveChoices(next)));

    /// <summary>Asks whether to close fully. Tests take its place.</summary>
    internal Func<(OnClose Answer, bool Remember)?> AskClosing;

    private (OnClose Answer, bool Remember)? AskHowToClose()
    {
        TaskDialogButton quit = new(DailyFinds.Closing.Quit), keep = new(DailyFinds.Closing.Keep);
        var page = new TaskDialogPage
        {
            Caption = AppInfo.Name, Heading = DailyFinds.Closing.Question, Text = DailyFinds.Closing.About + "\n\n" + DailyFinds.Closing.Files, AllowCancel = true,
            Buttons = { quit, keep, TaskDialogButton.Cancel }, DefaultButton = quit, Verification = new(DailyFinds.Closing.Remember)
        };
        var chosen = TaskDialog.ShowDialog(this, page);
        return chosen == quit ? (OnClose.Quit, page.Verification.Checked) : chosen == keep ? (OnClose.KeepRunning, page.Verification.Checked) : null;
    }

    internal void HideToTray()
    {
        StopPreview();
        away = true;
        Hide();
        // Once each time the app runs is enough.
        if (!toldHidden) newestNotice = false;
        toldHidden = toldHidden || ShowNotice(Words.Of("Daily Finds is still running"), Words.Of("It stays open for your daily notification. To close it fully, open it from here and choose Exit in the File menu."));
    }

    private void Exit() { exiting = true; Close(); }

    internal void RestoreFromTray()
    {
        startHidden = away = sent = exiting = false;
        if (!Visible && shownDate != app.Days.Today) ShowToday();
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        // With another window of the app open, this one cannot be used.
        if (InFront != Handle) { SetForegroundWindow(InFront); return; }
        Activate();
        Page.List.Focus();
    }

    /// <summary>The window of the app that can be used now: this one, or the one open in front of it.</summary>
    internal nint InFront => !IsWindowEnabled(Handle) && GetLastActivePopup(Handle) is var popup && popup != 0 && IsWindowVisible(popup) ? popup : Handle;

    // Whether the last notification was about new picks.
    private bool newestNotice;

    /// <summary>After opening a notification: today's picks, if that is what it was about and no other window is open.</summary>
    internal void ShowNewest()
    {
        if (newestNotice && IsWindowEnabled(Handle)) GoToday();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetLastActivePopup(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    protected override void SetVisibleCore(bool value)
    {
        if (startHidden && value) { if (!IsHandleCreated) CreateHandle(); value = false; }
        base.SetVisibleCore(value);
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); Page.List.Focus(); if (News != null) BeginInvoke(() => { ShowNews(); if (clock.Enabled) CheckAtStart(); }); else if (clock.Enabled) CheckAtStart(); _ = SayHeldSoon(); }

    // After the screen reader has read the new window.
    private async Task SayHeldSoon() { await Task.Delay(2000); if (!IsDisposed) SayHeld(); }

    private void CheckAtStart()
    {
        if (checkedAtStart) return;
        checkedAtStart = true;
        _ = CheckForUpdates(Asked.AtStart);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (waiting != null && e.CloseReason is not (CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)) Install(waiting, Reopen.No);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.Escape && StopIfPlaying()) return true;
        return base.ProcessCmdKey(ref message, key);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        switch (Closes(e.CloseReason))
        {
            case false: e.Cancel = true; HideToTray(); break;
            case null: e.Cancel = true; break;
            default:
                if (!sent && app.Syncing is { Any: true, Waiting: true } && e.CloseReason is not (CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)) { e.Cancel = true; _ = SendAndClose(); }
                break;
        }
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message message)
    {
        if (tray?.HandleMessage(message) == true) return;
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing.Cancel();
            clock.Dispose();
            tray?.Dispose();
            tray = null;
            app.Player.Dispose();
            rowMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
