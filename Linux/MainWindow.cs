namespace DailyFinds;

/// <summary>The window with today's picks, the finds and the history, and every command.</summary>
internal sealed partial class MainWindow
{
    private const string NewDayText = "New picks are ready. Press Control 1 to see them.";
    private const string PlayText = "Play Preview", StopText = "Stop Preview", ReturnKey = "Enter", UpdateMenu = "Help";
    private const int TicksBetweenTries = 20;
    private static string HowToUpdate => Services.FromPackage ? $"Quit {AppInfo.Name}, then open the downloaded file to install it over this version." : $"Quit {AppInfo.Name}, extract the archive, and run install.sh in it, as you did the first time.";
    private readonly Action<Choices, Choices> applied;
    private readonly Notebook tabs = new();
    private readonly Label status = new("") { Xalign = 0, UseUnderline = false, Wrap = true, MaxWidthChars = 90 };
    private readonly SearchEntry search = Ui.Named(new SearchEntry { PlaceholderText = "Search finds", WidthChars = 28 }, "Search finds");
    private readonly Label streak = Ui.Label("");
    private readonly AccelGroup keys = new();
    private DateOnly shown, lastToday;
    private PickKind? kind;
    private int ticks;
    private StartWindow? starting;
    private bool started, wanted, toldHidden;

    // Tests take the place of these, so that they open nothing and say nothing.
    internal Func<Uri, bool> OpenAddress = Desktop.OpenAddress;
    internal Action<string> Speak = Ui.Announce;
    internal Func<string, string, string, bool> Ask = (title, text, yes) => Ui.Ask(title, text, yes, "&Cancel");
    internal Func<string, string, bool> Offer = (title, text) => Ui.Long(title, text, "&Download", "&Not Now");
    internal Func<string, string, string?> AskNote = Dialogs.Note;
    internal Func<string, string, string, (string Note, string From)?> AskSend = Dialogs.Send;
    internal Func<Pick, Block?> AskBlock = Dialogs.Never;
    internal Action<string, string> Tell = Ui.Show;
    internal Func<(OnClose Answer, bool Remember)?> AskClosing = () => Dialogs.Closing();
    internal Func<string> Paste = () => Clipboard.Get(Gdk.Selection.Clipboard).WaitForText() ?? "";
    internal Action<string> Copy = text => { var board = Clipboard.Get(Gdk.Selection.Clipboard); board.Text = text; board.Store(); };
    /// <summary>What Quit does.</summary>
    internal Action Quit = Application.Quit;
    internal Func<string, string, bool> Notify;

    /// <param name="applied">Told about changed settings, with the new ones first.</param>
    internal MainWindow(Services app, Action<Choices, Choices> applied)
    {
        this.applied = applied;
        Notify = (title, text) => Desktop.Notify(title, text, false, () => Application.Invoke((_, _) => Open()));
        App = app;
        Previews = new(App.Finder);
        Window = new(AppInfo.Name) { IconName = Desktop.Id };
        Window.SetDefaultSize(820, 640);
        Window.AddAccelGroup(keys);
        var kinds = Ui.Choice<PickKind?>("Sho&w", [(null, "Everything"), (PickKind.Song, "Songs"), (PickKind.Artist, "Artists"), (PickKind.Album, "Albums")], null, next => { kind = next; ShowFinds(); }, out _);
        search.Changed += (_, _) => ShowFinds();
        search.Activated += (_, _) => { if (search.Text != "") Finds!.List.GrabFocus(); };
        Today = Page("Today", null, []);
        Finds = Page("Finds", Ui.Row(search, kinds), [Ui.Button("Edit Note...", SaveFind), Ui.Button("Remove...", RemoveFind), Ui.Button("Add from a Friend...", AddFromFriend)], RemoveFind);
        History = Page("History", streak, []);
        foreach (var page in Pages) { page.View.BorderWidth = 12; tabs.AppendPage(page.View, new Label(page.Title)); }
        tabs.SwitchPage += (_, args) => { if (args.PageNum == 1) ShowFinds(); else if (args.PageNum == 2) ShowHistory(); };
        status.Accessible.Role = Atk.Role.Statusbar;
        var body = Ui.Column(tabs, status);
        body.BorderWidth = 8;
        Ui.Grow(body, tabs);
        var bar = MenuBar();
        var all = new Box(Orientation.Vertical, 0);
        all.PackStart(bar, false, false, 0);
        all.PackStart(body, true, true, 0);
        Window.Add(all);
        all.ShowAll();
        Window.KeyPressEvent += Pressed;
        Window.DeleteEvent += (_, args) => { args.RetVal = true; Close(); };
        Window.FocusInEvent += (_, _) =>
        {
            Desktop.ClearNotice();
            Tick(false);
            _ = App.Syncing.Wake();
            // News that came while another program was in front is said now, if it is still true.
            if (Ui.TakeMissed() is { } news && news == Status) Speak(news);
        };
        Previews.Changed += ShowPlaying;
        Previews.Needs += text => Say(text);
        App.Days.DayFilled += day => Application.Invoke((_, _) => Filled(day));
        App.Trouble += Say;
        App.Learned += Learned;
        App.Done += AnnounceNewDay;
        App.Syncing.Received += Received;
        lastToday = App.Days.Today;
        ShowToday();

        [GLib.ConnectBefore]
        void Pressed(object sender, KeyPressEventArgs args)
        {
            if (SettingsWindow.Turned(tabs, args.Event)) args.RetVal = true;
            // Escape stops the preview from anywhere in the window.
            else if (args.Event.Key == Gdk.Key.Escape && Ui.Plain(args.Event) && Previews.Id != null) { StopPreview(); args.RetVal = true; }
        }
    }

    internal Services App { get; }
    internal Previews Previews { get; }
    internal Window Window { get; }
    internal PickPage Today { get; }
    internal PickPage Finds { get; }
    internal PickPage History { get; }
    private PickPage[] Pages => [Today, Finds, History];
    internal PickPage Current => Pages[Math.Max(0, tabs.CurrentPage)];
    private PickPage Active => starting?.Page ?? Current;
    private PickEntry? Entry => Active.Selected;
    internal string Status => status.Text;
    internal StartWindow? Starting => starting;
    private bool Visible => Window.Visible;
    /// <summary>True while a box or the settings are open.</summary>
    private static bool Busy => Ui.Box != null;
    internal bool InFront => Window.Visible && Ui.Front is { IsActive: true };

    private PickPage Page(string title, Widget? above, Button[] more, Action? remove = null) =>
        new(title, App.AboutText, Reading, TogglePreview, StopPreview, PickMenu(false), above,
        [
            Ui.Button(PlayText, TogglePreview), Ui.Button("Open", OpenDefault), Ui.Button("Full Song or Album", OpenFull), Ui.Button("Support the Artist...", Buy), Ui.Button("Save to Finds...", SaveFind),
            Ui.Button("Never Again...", NeverAgain), Ui.Button("Share", Share), .. more
        ], remove);

    // ---- Menus ----

    private MenuItem Item(string text, Action run, Gdk.Key? key = null, bool shift = false)
    {
        var item = new MenuItem(Ui.Keyed(text));
        item.Activated += (_, _) => run();
        if (key is { } letter) item.AddAccelerator("activate", keys, (uint)letter, Gdk.ModifierType.ControlMask | (shift ? Gdk.ModifierType.ShiftMask : 0), AccelFlags.Visible);
        return item;
    }

    private static MenuItem Sub(string text, Menu menu) => new(Ui.Keyed(text)) { Submenu = menu };

    private static Menu List(params MenuItem[] items)
    {
        var menu = new Menu();
        foreach (var item in items) menu.Append(item);
        return menu;
    }

    private MenuBar MenuBar()
    {
        // The pick commands work in the window for where to start too. The others wait until it is closed.
        Action Main(Action run) => () => { if (starting == null) run(); };
        var bar = new MenuBar();
        bar.Append(Sub("&File", List(
            Item("&Add a Find from a Friend...", Main(AddFromFriend), Gdk.Key.v, true), Item("&Export Finds as Text...", Main(() => Export(false))), Item("Export Finds as a &Spreadsheet...", Main(() => Export(true))),
            new SeparatorMenuItem(), Item("Se&ttings...", Main(ShowSettings), Gdk.Key.comma), Item("S&ync with Other Devices...", Main(() => ShowSyncing([]))), new SeparatorMenuItem(), Item("&Close Window", () => { if (starting is { } open) open.Close(); else Close(); }, Gdk.Key.w), Item("&Quit", () => Quit(), Gdk.Key.q))));
        bar.Append(Sub("&Pick", PickMenu(true)));
        bar.Append(Sub("&View", List(
            Item("&Today", GoToday, Gdk.Key.Key_1), Item("&Finds", Main(() => Go(Finds)), Gdk.Key.Key_2), Item("&History", Main(() => Go(History)), Gdk.Key.Key_3),
            Item("Your Music &Journey...", () => Tell("Your music journey", Journey.Text(App.Library, App.Genres, App.Days.Today)), Gdk.Key.Key_4),
            Item("&Search Finds", Main(() => { Go(Finds); search.GrabFocus(); }), Gdk.Key.f))));
        bar.Append(Sub("&Help", List(
            Item("&Keyboard Commands", () => Tell("Keyboard commands", KeyboardHelp)), Item("&What's New", () => Tell(WhatsNew.Title, WhatsNew.Now("Linux", Services.Version))), Item("Check for &Updates...", Main(() => _ = CheckForUpdates(true))), Item("&" + AppInfo.DonateText, Donate),
            Item("&About " + AppInfo.Name, () => Tell("About " + AppInfo.Name, AppInfo.AboutVersion(Services.Version.ToString()))))));
        return bar;
    }

    /// <summary>The commands for a pick, for the menu bar and for the menu of a list. Only those in the menu bar have keys.</summary>
    private Menu PickMenu(bool withKeys)
    {
        Gdk.Key? Key(Gdk.Key key) => withKeys ? key : null;
        Menu on = new(), support = new();
        var menu = List(
            Item("P&lay or Stop Preview", TogglePreview), Item("&Open", OpenDefault, Key(Gdk.Key.o)), Sub("Open O&n", on), Item("&Full Song or Album", OpenFull, Key(Gdk.Key.p)),
            withKeys ? Item("Support the &Artist...", Buy, Gdk.Key.u) : Sub("Support the &Artist", support), new SeparatorMenuItem(),
            Item("&Save to Finds, or Edit Note...", SaveFind, Key(Gdk.Key.s)), Item("Never A&gain...", NeverAgain, Key(Gdk.Key.b)), Item("S&hare, Copy as Text", Share, Key(Gdk.Key.c), true),
            Item("Sen&d to a Friend...", Send, Key(Gdk.Key.f), true), Item("&Where to Start with This Artist...", WhereToStart, Key(Gdk.Key.t)));
        menu.Shown += (_, _) => { FillPlatforms(on); FillBuying(support); };
        return menu;
    }

    private static void Clear(Menu menu) { foreach (var child in menu.Children) { menu.Remove(child); child.Destroy(); } }

    internal void FillPlatforms(Menu menu)
    {
        Clear(menu);
        if (Entry?.Pick is { } pick)
        {
            foreach (string platform in App.Library.Choices.Platforms) menu.Append(Item(Platforms.For(platform, Linked(pick)).Label, () => Open(platform)));
            foreach (var link in Platforms.Others(App.Library.Choices, Linked(pick), App.Lists.Pages(pick))) menu.Append(Item(link.Label, () => OpenLink(link, App.Lists.OpenedText(link))));
        }
        else menu.Append(new MenuItem("Nothing here yet") { Sensitive = false });
        menu.ShowAll();
    }

    /// <summary>The shops for the selected pick.</summary>
    internal void FillBuying(Menu menu)
    {
        Clear(menu);
        if (Entry?.Pick is { } pick) foreach (var link in Shops.For(pick, App.Lists.Pages(pick))) menu.Append(Item(link.Label, () => OpenShop(link)));
        else menu.Append(new MenuItem("Nothing here yet") { Sensitive = false });
        menu.ShowAll();
    }

    internal const string KeyboardHelp = """
        Up and Down: move through the list
        Tab: move to the details, then the buttons
        Enter: play or stop a preview of the selected pick
        Escape: stop the preview
        Control O: open the pick on your platform
        Control P: go to the full song or album, on the exact page if one is known
        Control U: support the artist by buying their music, with a choice of shops
        Control S: save the pick to Finds, or edit its note
        Control B: never again
        Control T: where to start with this artist, with their best-known songs and albums
        Control Shift C: copy the pick as text, to share
        Control Shift F: send the pick to a friend
        Control Shift V: add a find a friend sent you, after copying their message
        Control 1: Today
        Control 2: Finds
        Control 3: History
        Control 4: your music journey
        Control Tab: the next page. With Shift, the page before
        Control F: search your finds
        Delete: remove the selected find
        Control Comma: Settings
        Shift F10 or the Menu key: menu for the selected pick
        Control W: close the window. With the daily notification on, you choose whether the app keeps running
        Control Q: quit
        """;

    // ---- The window ----

    internal void Open()
    {
        if (Ui.Box is { } box)
        {
            // Only the box can be used until it is closed.
            wanted = !Window.Visible;
            box.Present();
            return;
        }
        if (!Window.Visible)
        {
            if (App.Days.Today != shown) ShowToday();
            Window.Show();
            Ui.Opened(Window);
            Focus(Current);
        }
        (starting?.Window ?? Window).Present();
        Desktop.ClearNotice();
        ShowNews();
    }

    /// <summary>With the daily notification on, the app can wait in the background. Opening it again brings the window back.</summary>
    internal void Close()
    {
        starting?.Close();
        StopPreview();
        bool asks = App.Library.Choices.Closing == OnClose.Ask;
        switch (HowToClose())
        {
            case null: Focus(Current); return;
            case OnClose.Quit: Quit(); return;
        }
        // Whoever just chose this needs no notification about it.
        if (asks) toldHidden = true;
        Window.Hide();
        Ui.Gone(Window);
        // Once each time the app runs is enough.
        toldHidden = toldHidden || Notify(AppInfo.Name + " is still running", $"It stays open for your daily notification. To get the window back, open {AppInfo.Name} again. To close it fully, press Control Q in the window.");
    }

    /// <summary>Sends the last changes to the other devices before the app closes, for a few seconds at most.</summary>
    /// <returns>False when someone opened the app again in the meantime.</returns>
    internal bool SendLast()
    {
        if (!App.Syncing.Any || !App.Syncing.Waiting) return true;
        if (Window.Visible) { Window.Hide(); Ui.Gone(Window); }
        var sending = App.Syncing.Now(false);
        for (var until = System.Diagnostics.Stopwatch.StartNew(); !sending.IsCompleted && until.Elapsed.TotalSeconds < 6 && !Window.Visible; Thread.Sleep(10))
            while (Application.EventsPending()) Application.RunIteration(false);
        return !Window.Visible;
    }

    internal void Start()
    {
        started = true;
        SyncThenWork();
        LearnToday();
        _ = CheckForUpdates(false);
        if (App.Library.DamagedFiles.Count > 0) Tell("Some saved files could not be read", $"These files could not be read: {string.Join(", ", App.Library.DamagedFiles)}.\n\nThey were left exactly as they are, and nothing new will be saved to them. They are in this folder:\n{App.Library.Folder}\n\nIf you have a backup, quit {AppInfo.Name} and put it there. To start fresh, move the damaged file somewhere else.");
        if (wanted) Open(); else ShowNews();
    }

    internal void Tick(bool count = true)
    {
        if (!started) return;
        TimeZoneInfo.ClearCachedData();
        bool newDay = App.Days.Today != lastToday;
        if (newDay)
        {
            lastToday = App.Days.Today;
            if (!Window.Visible) ShowToday();
        }
        if (newDay || count && ++ticks % TicksBetweenTries == 0) _ = App.Work();
        _ = CheckForUpdates(false);
        AnnounceNewDay();
    }

    // ---- Views ----

    private void Focus(PickPage page) => page.List.GrabFocus();

    private void Go(PickPage page)
    {
        Open();
        tabs.CurrentPage = Array.IndexOf(Pages, page);
        Focus(page);
    }

    internal void GoToday()
    {
        if (starting != null || Busy) return;
        if (App.Days.Today != shown) ShowToday();
        if (Status == NewDayText) Write("");
        Go(Today);
    }

    internal void ShowFinds() => Finds.Show(App.Lists.Finds(search.Text, kind, "Nothing is saved yet. Press Control S on a pick to save it."));

    internal void ShowHistory()
    {
        streak.Visible = App.Library.Choices.ShowStreak;
        streak.Text = App.Lists.StreakText(App.Days.Today);
        History.Show(App.Lists.History(App.Days.Today, shown));
    }

    /// <summary>Puts a message in the status line and has Orca say it.</summary>
    internal void Say(string text)
    {
        Write(text);
        Speak(text);
    }

    private void ShowStatus(string text) => status.Text = text;
    private void Write(string text) { if (starting != null) starting.Status = text; else ShowStatus(text); }

    /// <summary>For news, which must still be there after the window for where to start closes.</summary>
    private void News(string text)
    {
        status.Text = text;
        Say(text);
    }

    // ---- What can be done with a pick ----

    private void ShowPlaying()
    {
        string text = Previews.Id == null ? PlayText : StopText;
        foreach (var page in Pages) page.Play.Label = text;
        if (starting != null) starting.Page.Play.Label = text;
        if (Previews.Id == null) ClearOld();
    }

    internal void Buy()
    {
        if (Chosen() == null) return;
        var menu = new Menu();
        FillBuying(menu);
        menu.AttachToWidget(Active.List, null);
        menu.PopupAtWidget(Active.List, Gdk.Gravity.Center, Gdk.Gravity.NorthWest, null);
        menu.SelectFirst(false);
    }

    private void Export(bool csv)
    {
        if (App.Library.Finds.Count == 0) { Say("There are no finds to export yet."); return; }
        var panel = new FileChooserDialog("Export finds", Ui.Front, FileChooserAction.Save) { DoOverwriteConfirmation = true, CurrentName = csv ? "My finds.csv" : "My finds.txt" };
        if (!Ui.Run(panel, "&Save", "&Cancel", null, out string path)) return;
        if (Path.GetExtension(path) == "" && !File.Exists(path + (csv ? ".csv" : ".txt"))) path += csv ? ".csv" : ".txt";
        if (Saved(() => File.WriteAllText(path, csv ? FindsExport.Csv(App.Library.Finds) : FindsExport.Text(App.Library.Finds), new System.Text.UTF8Encoding(csv)))) Say("Exported.");
    }

    internal async void WhereToStart()
    {
        if (starting != null || Chosen() is not { } pick) return;
        StopPreview();
        string name = pick.MainArtist ?? pick.ArtistName;
        // Not disposed here, because the window closes long after this method is done.
        var stop = new CancellationTokenSource();
        var page = new PickPage("Best-known music", App.AboutText, _ => { }, TogglePreview, StopPreview, PickMenu(false), null,
            [Ui.Button(PlayText, TogglePreview), Ui.Button("Open", OpenDefault), Ui.Button("Full Song or Album", OpenFull), Ui.Button("Support the Artist...", Buy), Ui.Button("Save to Finds...", SaveFind)]);
        var sheet = starting = new StartWindow(name, page, StopPreview);
        page.Show([new("Looking for their best-known music...", default, null)], true);
        sheet.Closed += () => { StopPreview(); starting = null; stop.Cancel(); Focus(Current); };
        sheet.Show(Window, keys);
        string? trouble = null;
        IReadOnlyList<Pick> found = [];
        try { found = await Task.Run(() => App.Guide.WhereToStart(pick, App.Library.Choices.Lyrics, stop.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Exception) { trouble = "This could not be looked up right now. Close this window and try again in a moment."; }
        if (starting != sheet) return;
        page.Show(found.Count > 0 ? [.. found.Select(row => new PickEntry($"{row.Kind}: {row.Title}", App.Days.Today, row))] : [new(trouble ?? $"Nothing certain was found for {name}. This comes from Deezer, which does not have everyone.", default, null)], true);
        Say(found.Count > 0 ? $"{Count(PickKind.Song)} and {Count(PickKind.Album)}. {ReturnKey} plays a preview." : page.Entries[0].Text);

        string Count(PickKind kind) => found.Count(row => row.Kind == kind) is var count && count == 1 ? $"1 {kind.ToString().ToLowerInvariant()}" : $"{count} {kind.ToString().ToLowerInvariant()}s";
    }

    // ---- Settings ----

    private void ShowSettings()
    {
        var before = App.Library.Choices;
        var blocks = App.Library.Blocks;
        using var window = new SettingsWindow(App, before, false);
        if (window.Run() is { } next && Saved(() => DayNotice.Save(App.Library, next, DateTimeOffset.Now))) Applied(before);
        else if (!blocks.SequenceEqual(App.Library.Blocks)) { App.Forget(); _ = App.Work(); }
    }

    private void Applied(Choices before)
    {
        // A problem that is still there with the new choices is worth hearing again.
        App.Forget();
        lastToday = App.Days.Today;
        Say("Settings saved. " + SettingsText.StartsNext);
        applied(App.Library.Choices, before);
        if (Current == History) ShowHistory();
        _ = App.Work();
    }
}

/// <summary>An artist's best-known songs and albums. The main window does the work, on the row selected here.</summary>
internal sealed class StartWindow
{
    private readonly Label status = new("") { Xalign = 0, UseUnderline = false, Wrap = true, MaxWidthChars = 70 };
    private bool closed;
    internal Window Window { get; }
    internal PickPage Page { get; }
    internal string Status { get => status.Text; set => status.Text = value; }
    internal event Action? Closed;

    internal StartWindow(string artist, PickPage page, Action stop)
    {
        Page = page;
        Window = new("Where to start with " + artist) { Modal = true, DestroyWithParent = true };
        Window.SetDefaultSize(700, 500);
        status.Accessible.Role = Atk.Role.Statusbar;
        var all = Ui.Column(page.View, status, Ui.Row(Ui.Button("&Close", Close)));
        all.BorderWidth = 12;
        Ui.Grow(all, page.View);
        Window.Add(all);
        Window.DeleteEvent += (_, args) => { args.RetVal = true; Close(); };
        Window.KeyPressEvent += Pressed;

        // Escape first stops a preview, and closes the window when nothing plays.
        [GLib.ConnectBefore]
        void Pressed(object sender, KeyPressEventArgs args)
        {
            if (args.Event.Key != Gdk.Key.Escape || !Ui.Plain(args.Event)) return;
            if (page.Play.Label == "Play Preview") Close(); else stop();
            args.RetVal = true;
        }
    }

    internal void Show(Window owner, AccelGroup keys)
    {
        Window.TransientFor = owner;
        Window.AddAccelGroup(keys);
        Window.ShowAll();
        Ui.Opened(Window);
        Page.List.GrabFocus();
    }

    internal void Close()
    {
        if (closed) return;
        closed = true;
        Ui.Gone(Window);
        Ui.Finish(Window);
        Closed?.Invoke();
    }
}
