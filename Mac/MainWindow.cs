using System.Text;

namespace DailyFinds;

/// <summary>The window with today's picks, the finds and the history, and every command.</summary>
internal sealed class MainWindow
{
    private const string NewDayText = "New picks are ready. Press Command 1 to see them.", Finding = "Finding a preview...";
    private const string PlayText = "Play Preview", StopText = "Stop Preview";
    private const int TicksBetweenTries = 20;
    private readonly Action<Choices, Choices> applied;
    private readonly NSTabView tabs = new();
    private readonly NSTextField status = Ui.Note("", 700);
    private readonly NSSearchField search = new() { PlaceholderString = "Search finds", AccessibilityLabel = "Search finds" };
    private readonly NSPopUpButton kind;
    private readonly NSTextField streak = Ui.Label("");
    private readonly List<Menus.Filler> fillers = [];
    private DateOnly shown, lastToday, announced;
    private DateTime nextCheck;
    private int ticks;
    private StartWindow? starting;
    private string? fullOffered;
    private Version? told;
    private bool checking, started, offeredLater;

    private const string PlainText = "public.utf8-plain-text";
    // Tests take the place of these, so that they open nothing and say nothing.
    internal Func<Uri, bool> OpenAddress = address => NSWorkspace.SharedWorkspace.OpenUrl(new NSUrl(address.AbsoluteUri));
    internal Action<string> Speak = Ui.Announce;
    internal Func<string, string, string, bool> Ask = (title, text, yes) => Ui.Ask(Ui.Box(title, text, yes, "Cancel"));
    internal Func<string, string, bool> Offer = (title, text) => Ui.Long(Ui.Box(title, "", "Download", "Not Now"), title, text);
    internal Func<string, string, string?> AskNote = Dialogs.Note;
    internal Func<string, string, string, (string Note, string From)?> AskSend = Dialogs.Send;
    internal Func<Pick, Block?> AskBlock = Dialogs.Never;
    internal Action<string, string> Tell = Ui.Show;
    internal Func<string> Paste = () => NSPasteboard.GeneralPasteboard.GetStringForType(PlainText) ?? "";
    internal Action<string> Copy = text => { NSPasteboard.GeneralPasteboard.ClearContents(); NSPasteboard.GeneralPasteboard.SetStringForType(text, PlainText); };

    /// <param name="applied">Told about changed settings, with the new ones first.</param>
    internal MainWindow(Services app, Action<Choices, Choices> applied)
    {
        this.applied = applied;
        App = app;
        Previews = new(App.Finder);
        Window = new PickWindow(new(0, 0, 820, 620), NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, StopPreview)
        {
            Title = AppInfo.Name, ContentMinSize = new(640, 480), FrameAutosaveName = "Main"
        };
        Window.ReleaseWhenClosed(false);
        Window.WillClose += (_, _) => Previews.Stop();

        var kinds = Ui.Choice<PickKind?>("Show", [(null, "Everything"), (PickKind.Song, "Songs"), (PickKind.Artist, "Artists"), (PickKind.Album, "Albums")], null, _ => ShowFinds(), out kind);
        search.WidthAnchor.ConstraintEqualTo(240).Active = true;
        search.Changed += (_, _) => ShowFinds();
        search.SendsWholeSearchString = true;
        search.Activated += (_, _) => { ShowFinds(); if (search.StringValue != "") Window!.MakeFirstResponder(Finds!.Table); };
        Today = Page("Today", null, []);
        Finds = Page("Finds", Ui.Row(search, kinds), [Ui.Button("Edit Note...", SaveFind), Ui.Button("Remove...", RemoveFind), Ui.Button("Add from a Friend...", AddFromFriend)]);
        History = Page("History", streak, []);
        Finds.Table.Removed += RemoveFind;
        foreach (var page in Pages)
        {
            var body = new NSView();
            Ui.Fill(body, page.View, 12);
            tabs.Add(new NSTabViewItem { Label = page.Title, View = body });
        }
        tabs.DidSelect += (_, _) => { Window.RecalculateKeyViewLoop(); if (Current == Finds) ShowFinds(); else if (Current == History) ShowHistory(); };
        var all = Ui.Column(tabs, status);
        Ui.Wide(all, tabs, status);
        Ui.Fill(Window.ContentView!, all);
        Window.InitialFirstResponder = Today.Table;
        Ui.TabOrder(Window);
        if (!Window.SetFrameUsingName("Main")) Window.Center();
        BuildMenus();
        Previews.Changed += ShowPlaying;
        App.Days.DayFilled += day => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => Filled(day));
        App.Trouble += Say;
        App.Learned += Learned;
        App.Done += AnnounceNewDay;
        lastToday = App.Days.Today;
        ShowToday();
    }

    internal Services App { get; }
    internal Previews Previews { get; }
    internal NSWindow Window { get; }
    internal PickPage Today { get; }
    internal PickPage Finds { get; }
    internal PickPage History { get; }
    private PickPage[] Pages => [Today, Finds, History];
    internal PickPage Current => Pages[Math.Max(0, (int)tabs.IndexOf(tabs.Selected))];
    private PickPage Active => starting?.Page ?? Current;
    private PickEntry? Entry => Active.Selected;
    internal string Status => status.StringValue;
    internal StartWindow? Starting => starting;
    internal bool InFront => Window.IsVisible && NSApplication.SharedApplication.Active;

    private PickPage Page(string title, NSView? above, NSButton[] more) =>
        new(title, App.AboutText, Reading, TogglePreview, StopPreview, PickMenu(title, false), above,
        [
            Ui.Button(PlayText, TogglePreview), Ui.Button("Open", OpenDefault), Ui.Button("Full Song or Album", OpenFull), Ui.Button("Support the Artist...", Buy), Ui.Button("Save to Finds...", SaveFind),
            Ui.Button("Never Again...", NeverAgain), Ui.Button("Share", Share), .. more
        ]);

    // ---- Menus ----

    private void BuildMenus()
    {
        var application = Menus.Sub(AppInfo.Name,
            Menus.Item("About " + AppInfo.Name, () => Tell("About " + AppInfo.Name, AppInfo.AboutVersion(Services.Version.ToString()))),
            Menus.Item("Check for Updates...", () => { Open(); _ = CheckForUpdates(true); }), NSMenuItem.SeparatorItem,
            Menus.Item("Settings...", ShowSettings, ",", can: () => starting == null), NSMenuItem.SeparatorItem,
            Menus.Own("Hide " + AppInfo.Name, "hide:", "h"), Menus.Own("Hide Others", "hideOtherApplications:", "h", NSEventModifierMask.CommandKeyMask | NSEventModifierMask.AlternateKeyMask), Menus.Own("Show All", "unhideAllApplications:"),
            NSMenuItem.SeparatorItem, Menus.Own("Quit " + AppInfo.Name, "terminate:", "q"));
        var file = Menus.Sub("File",
            Menus.Item("Add a Find from a Friend...", () => { Open(); AddFromFriend(); }, "v", true, () => starting == null), Menus.Item("Export Finds as Text...", () => { Open(); Export(false); }), Menus.Item("Export Finds as a Spreadsheet...", () => { Open(); Export(true); }),
            NSMenuItem.SeparatorItem, Menus.Own("Close Window", "performClose:", "w"));
        // The Mac's own commands. Without them, copy and paste would not work in the text fields.
        var edit = Menus.Sub("Edit",
            Menus.Own("Undo", "undo:", "z"), Menus.Own("Redo", "redo:", "z", NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask), NSMenuItem.SeparatorItem,
            Menus.Own("Cut", "cut:", "x"), Menus.Own("Copy", "copy:", "c"), Menus.Own("Paste", "paste:", "v"), Menus.Own("Select All", "selectAll:", "a"));
        var view = Menus.Sub("View",
            Menus.Item("Today", GoToday, "1", can: () => starting == null), Menus.Item("Finds", () => Go(Finds), "2", can: () => starting == null), Menus.Item("History", () => Go(History), "3", can: () => starting == null),
            Menus.Item("Your Music Journey...", () => Tell("Your music journey", Journey.Text(App.Library, App.Genres, App.Days.Today)), "4"),
            Menus.Item("Search Finds", () => { Go(Finds); Window.MakeFirstResponder(search); }, "f", can: () => starting == null));
        var window = Menus.Sub("Window", Menus.Own("Minimize", "performMiniaturize:", "m"), Menus.Item(AppInfo.Name, Open, "0"));
        var help = Menus.Sub("Help", Menus.Item("Keyboard Commands", () => Tell("Keyboard commands", KeyboardHelp)), Menus.Item(AppInfo.DonateText, () => { Open(); Donate(); }));
        NSApplication.SharedApplication.MainMenu = Menus.Menu("", application, file, edit, new NSMenuItem("Pick") { Submenu = PickMenu("Pick", true) }, view, window, help);
        NSApplication.SharedApplication.WindowsMenu = window.Submenu!;
        NSApplication.SharedApplication.HelpMenu = help.Submenu!;
    }

    /// <summary>The commands for a pick, for the menu bar and for the menu of a list. Only those in the menu bar have keys.</summary>
    private NSMenu PickMenu(string title, bool keys)
    {
        string Key(string key) => keys ? key : "";
        bool Can() => Window.IsVisible && Entry?.Pick != null;
        var on = Menus.Sub("Open On");
        var support = Menus.Sub("Support the Artist");
        var items = new List<NSMenuItem>
        {
            Menus.Item("Play or Stop Preview", TogglePreview, can: Can), Menus.Item("Open", OpenDefault, Key("o"), can: Can), on, Menus.Item("Full Song or Album", OpenFull, Key("p"), can: Can),
            keys ? Menus.Item("Support the Artist...", Buy, "u", can: Can) : support, NSMenuItem.SeparatorItem,
            Menus.Item("Save to Finds, or Edit Note...", SaveFind, Key("s"), can: Can), Menus.Item("Never Again...", NeverAgain, Key("b"), can: Can), Menus.Item("Share, Copy as Text", Share, Key("c"), keys, Can),
            Menus.Item("Send to a Friend...", Send, Key("f"), keys, Can), Menus.Item("Where to Start with This Artist...", WhereToStart, Key("t"), can: () => starting == null && Can())
        };
        var menu = Menus.Menu(title, [.. items]);
        Fill(on.Submenu!, FillPlatforms);
        Fill(support.Submenu!, FillBuying);
        // The menu of a list is for the row it was opened on.
        if (!keys) Fill(menu, _ => { if (Active.Table is var table && table.ClickedRow >= 0) Active.Select((int)table.ClickedRow); });
        return menu;
    }

    private void Fill(NSMenu menu, Action<NSMenu> fill)
    {
        // A menu does not keep its delegate, so it is kept here.
        var filler = new Menus.Filler(fill);
        fillers.Add(filler);
        menu.Delegate = filler;
        if (menu.Count == 0) fill(menu);
    }

    internal void FillPlatforms(NSMenu menu)
    {
        menu.RemoveAllItems();
        if (tabs.Count == 0 || Entry?.Pick is not { } pick) { menu.AddItem(new NSMenuItem("Nothing here yet") { Enabled = false }); return; }
        foreach (string platform in App.Library.Choices.Platforms) menu.AddItem(Menus.Item(Platforms.For(platform, Linked(pick)).Label, () => Open(platform)));
        foreach (var link in Platforms.Others(App.Library.Choices, Linked(pick), App.Lists.Pages(pick))) menu.AddItem(Menus.Item(link.Label, () => OpenLink(link, App.Lists.OpenedText(link))));
    }

    /// <summary>The shops for the selected pick.</summary>
    internal void FillBuying(NSMenu menu)
    {
        menu.RemoveAllItems();
        if (tabs.Count == 0 || Entry?.Pick is not { } pick) { menu.AddItem(new NSMenuItem("Nothing here yet") { Enabled = false }); return; }
        foreach (var link in Shops.For(pick, App.Lists.Pages(pick))) menu.AddItem(Menus.Item(link.Label, () => OpenShop(link)));
    }

    internal const string KeyboardHelp = """
        Return: play or stop a preview of the selected pick
        Escape: stop the preview
        Command O: open the pick on your platform
        Command P: go to the full song or album, on the exact page if one is known
        Command U: support the artist by buying their music, with a choice of shops
        Command S: save the pick to Finds, or edit its note
        Command B: never again
        Command T: where to start with this artist, with their best-known songs and albums
        Shift Command C: copy the pick as text, to share
        Shift Command F: send the pick to a friend
        Shift Command V: add a find a friend sent you, after copying their message
        Command 1: Today
        Command 2: Finds
        Command 3: History
        Command 4: your music journey
        Command F: search your finds
        Delete: remove the selected find
        Command Comma: Settings
        Command 0: open the window again after closing it. Opening the app from the Dock does the same
        Command W: close the window. The app keeps running, so the daily notification can still come
        Command Q: quit
        Tab: move on to the details and the search. To reach the buttons with Tab as well, turn on Keyboard navigation in System Settings, under Keyboard
        With VoiceOver, VO Shift M opens the menu for the selected pick
        """;

    // ---- The day ----

    internal void Open()
    {
        if (NSApplication.SharedApplication.ModalWindow is { } box)
        {
            // Only the box can be used until it is closed.
            NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
            box.MakeKeyAndOrderFront(null);
            return;
        }
        if (!Window.IsVisible && App.Days.Today != shown) ShowToday();
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        if (Window.IsMiniaturized) Window.Deminiaturize(null);
        Window.MakeKeyAndOrderFront(null);
        AppDelegate.ClearNotice();
    }

    internal void Start()
    {
        started = true;
        _ = App.Work();
        LearnToday();
        _ = CheckForUpdates(false);
        if (App.Library.DamagedFiles.Count > 0) Tell("Some saved files could not be read", $"These files could not be read: {string.Join(", ", App.Library.DamagedFiles)}.\n\nThey were left exactly as they are, and nothing new will be saved to them. They are in this folder:\n{App.Library.Folder}\n\nIf you have a backup, quit {AppInfo.Name} and put it there. To start fresh, move the damaged file somewhere else.");
    }

    internal void Tick()
    {
        if (!started) return;
        TimeZoneInfo.ClearCachedData();
        NSTimeZone.ResetSystemTimeZone();
        bool newDay = App.Days.Today != lastToday;
        if (newDay)
        {
            lastToday = App.Days.Today;
            if (!Window.IsVisible) ShowToday();
        }
        if (newDay || ++ticks % TicksBetweenTries == 0) _ = App.Work();
        _ = CheckForUpdates(false);
        AnnounceNewDay();
    }

    /// <summary>Says once that a new day can be opened, when its picks are there or the search for them has ended.</summary>
    private void AnnounceNewDay()
    {
        var today = App.Days.Today;
        if (today <= shown || today == announced || !Window.IsVisible || NSApplication.SharedApplication.ModalWindow != null) return;
        DayPicks? day = null;
        if (Services.Try(() => day = App.Days.Ready()) is { } trouble) { Say(trouble); return; }
        if (day?.Date != today || day.Missing().Any() && App.Working) return;
        announced = today;
        News(NewDayText);
    }

    internal void Filled(DayPicks day)
    {
        AnnounceNewDay();
        if (day.Date != shown) return;
        bool waiting = Today.Entries.Any(entry => entry.Pick == null && !entry.OnThisDay);
        Today.Show(App.Lists.Today(day, day.Date));
        LearnToday();
        if (waiting && !day.Missing().Any()) News("All of today's picks are here.");
    }

    internal void ShowToday()
    {
        DayPicks? day = null;
        string? trouble = Services.Try(() => day = App.Days.Ready());
        shown = day?.Date ?? App.Days.Today;
        Today.Show(App.Lists.Today(day, shown), true);
        LearnToday();
        if (trouble != null) Say(trouble);
    }

    // ---- Views ----

    private void Go(PickPage page)
    {
        Open();
        tabs.SelectAt(Array.IndexOf(Pages, page));
        Window.MakeFirstResponder(page.Table);
    }

    internal void GoToday()
    {
        if (starting != null || NSApplication.SharedApplication.ModalWindow != null) return;
        if (App.Days.Today != shown) ShowToday();
        if (Status == NewDayText) Write("");
        Go(Today);
    }

    internal void ShowFinds() => Finds.Show(App.Lists.Finds(search.StringValue, kind.IndexOfSelectedItem <= 0 ? null : (PickKind)((int)kind.IndexOfSelectedItem - 1), "Nothing is saved yet. Press Command S on a pick to save it."));

    internal void ShowHistory()
    {
        streak.Hidden = !App.Library.Choices.ShowStreak;
        streak.StringValue = App.Lists.StreakText(App.Days.Today);
        History.Show(App.Lists.History(App.Days.Today, shown));
    }

    /// <summary>Puts a message in the status line and has VoiceOver say it.</summary>
    internal void Say(string text)
    {
        Write(text);
        Speak(text);
    }

    private void Write(string text) { if (starting != null) starting.Status = text; else status.StringValue = text; }

    /// <summary>For news, which must still be there after the window for where to start closes.</summary>
    private void News(string text)
    {
        status.StringValue = text;
        Say(text);
    }

    // ---- What can be done with a pick ----

    private Pick? Chosen()
    {
        if (Entry?.Pick is { } pick) return pick;
        Say(Entry == null || Active != Today ? "Nothing is selected." : "This one has not been found yet.");
        return null;
    }

    private void Listened(PickEntry entry)
    {
        if (starting == null && !entry.OnThisDay && entry.Date == App.Days.Today && Current != Finds && Services.Try(() => App.Library.MarkActive(entry.Date)) is { } trouble) Say(trouble);
    }

    internal async void TogglePreview() => await Preview();

    internal async Task Preview()
    {
        if (Chosen() is not { } pick || Entry is not { } entry) return;
        if (fullOffered == pick.Id && (starting?.Status ?? Status).StartsWith("No preview found.", StringComparison.Ordinal)) { OpenFull(); return; }
        bool same = Previews.Id == pick.Id;
        StopPreview();
        if (same) return;
        Write(Finding);
        var playing = Previews.Play(pick, App.Library.Choices.Lyrics);
        // A look in every alphabet can take a while, and silence would sound as if nothing happened.
        if (await Task.WhenAny(playing, Task.Delay(4000)) != playing && Previews.Id == pick.Id) Speak("Still looking for a preview.");
        switch (await playing)
        {
            case PreviewEnd.Playing:
                // The song's own name is already known, so only say what an artist or album is playing.
                if (pick.Kind == PickKind.Song) Write("Playing " + Previews.Title); else Say("Playing " + Previews.Title);
                Listened(entry);
                break;
            case PreviewEnd.None:
                fullOffered = pick.Id;
                var (what, platform, exact) = App.Lists.Whole(pick);
                Say("No preview found. Press Return again " + (exact ? $"for {what} on {platform}." : $"to search {platform} for {what}."));
                break;
            case PreviewEnd.Unreachable: Say("The preview could not be reached. Try again in a moment."); break;
        }
    }

    internal void StopPreview()
    {
        Previews.Stop();
        ClearOld();
    }

    private void ClearOld()
    {
        static bool Old(string text) => text == Finding || text.StartsWith("Playing ", StringComparison.Ordinal);
        if (Old(Status)) status.StringValue = "";
        if (starting != null && Old(starting.Status)) starting.Status = "";
    }

    private void ShowPlaying()
    {
        string text = Previews.Id == null ? PlayText : StopText;
        foreach (var page in Pages) page.Play.Title = text;
        if (starting != null) starting.Page.Play.Title = text;
        if (Previews.Id == null) ClearOld();
    }

    internal void Buy()
    {
        if (Chosen() == null) return;
        var menu = new NSMenu("Support the Artist");
        FillBuying(menu);
        menu.PopUpMenu(menu.ItemAt(0), new CGPoint(20, 20), Active.Table);
    }

    private void OpenShop(PlatformLink link)
    {
        string shop = link.Label.Split(',')[0];
        OpenLink(link, shop == "Artist's own site" ? "Opened the artist's own site." : (link.Exact ? $"Opened the {char.ToLowerInvariant(shop[0])}{shop[1..]}." : $"Opened a search on {shop["Search ".Length..]}.") + " Nothing is bought until you pay there.");
    }

    private Pick Linked(Pick pick) => App.Lists.Linked(pick);

    internal void Donate() => Write(OpenAddress(AppInfo.Donate) ? AppInfo.DonateOpened : "The donation page could not be opened. It is " + AppInfo.Donate.AbsoluteUri);

    private void OpenLink(PlatformLink link, string said)
    {
        if (Entry is not { } entry) return;
        if (!OpenAddress(link.Address)) { Say("Your browser could not be opened."); return; }
        Write(said);
        Listened(entry);
    }

    internal void OpenFull() { if (Chosen() is { } pick) Open(Platforms.Full(App.Library.Choices, Linked(pick))); }
    internal void OpenDefault() => Open(App.Library.Choices.DefaultPlatform);

    private void Open(string platform)
    {
        if (Chosen() is not { } pick) return;
        var link = Platforms.For(platform, Linked(pick));
        OpenLink(link, link.Exact ? $"Opened in {platform}." : $"Searching {platform}.");
    }

    /// <summary>Saves something the user asked for, or explains why it could not.</summary>
    private bool Saved(Action save)
    {
        if (Services.Try(save) is not { } trouble) return true;
        Tell("Not saved", trouble);
        return false;
    }

    internal void SaveFind()
    {
        if (Chosen() is not { } pick || Entry is not { } entry) return;
        if (AskNote(Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName), App.Library.Find(pick)?.Note ?? "") is not { } note) return;
        bool added = false;
        if (!Saved(() => added = App.Library.Keep(pick, entry.Date, note))) return;
        if (Current == Finds) ShowFinds();
        Say(added ? "Saved to Finds." : "Note saved.");
    }

    internal void RemoveFind()
    {
        if (starting != null || Current != Finds || Entry?.Find is not { } find) return;
        if (!Ask("Remove from Finds?", Picker.NameOf(find.Pick.Kind, find.Pick.Title, find.Pick.ArtistName), "Remove")) return;
        if (!Saved(() => App.Library.SaveFinds(App.Library.Finds.Where(row => row != find)))) return;
        ShowFinds();
        Window.MakeFirstResponder(Finds.Table);
        Say("Removed.");
    }

    internal void NeverAgain()
    {
        if (Chosen() is not { } pick) return;
        if (pick is { Kind: PickKind.Artist, ArtistIds.Count: 0, GenreId: "" }) { Say("There is not enough to go on here, so this artist cannot be kept away."); return; }
        if (AskBlock(pick) is not { } block || !Saved(() => App.Library.Never(block))) return;
        App.Forget();
        Say($"Never again, from your next new picks: {block.Name}. You can undo this in Settings.");
        if (started) _ = App.Work();
    }

    internal void Share()
    {
        if (Chosen() is not { } pick) return;
        Copy(ShareText.For(pick, Platforms.For(App.Library.Choices.DefaultPlatform, Linked(pick))).ReplaceLineEndings("\n"));
        Say("Copied.");
    }

    /// <summary>Copies one message that anyone can read, and that a friend's copy of the app can add to Finds.</summary>
    internal void Send()
    {
        if (Chosen() is not { } pick) return;
        string note = Entry!.Find is { From: null } find ? find.Note : App.Library.OwnNote(pick);
        if (AskSend(Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName), note, App.Library.Choices.SenderName) is not { } answer) return;
        if (answer.From != App.Library.Choices.SenderName) Services.Try(() => App.Library.SaveChoices(App.Library.Choices with { SenderName = answer.From }));
        Copy(FindMessage.Write(pick, answer.Note, answer.From, Platforms.For(App.Library.Choices.DefaultPlatform, Linked(pick))).ReplaceLineEndings("\n"));
        Say("Copied. Paste it into a text, email or chat to your friend.");
    }

    internal void AddFromFriend()
    {
        if (FindMessage.Read(Paste(), App.Genres, App.Countries) is not { } got) { Tell("Add a find from a friend", "No find was found in what you copied. Copy your friend's whole message, down to its last line, and then choose this again."); return; }
        string name = Picker.NameOf(got.Pick.Kind, got.Pick.Title, got.Pick.ArtistName), from = got.From == "" ? "a friend" : got.From;
        if (App.Library.HasFind(got.Pick)) { Say($"{name} is already in your finds."); return; }
        if (!Ask("Add this to your finds?", $"{ShareText.Line(got.Pick)}\nFrom {from}{(got.Note == "" ? "" : ", who says: " + got.Note)}", "Add")) return;
        if (!Saved(() => App.Library.SaveFinds(App.Library.Finds.Append(new(got.Pick, App.Days.Today, got.Note, from))))) return;
        if (Current == Finds) ShowFinds();
        Say($"Added to Finds: {name}, from {from}.");
    }

    private void Export(bool csv)
    {
        if (App.Library.Finds.Count == 0) { Say("There are no finds to export yet."); return; }
        using var panel = new NSSavePanel { NameFieldStringValue = csv ? "My finds.csv" : "My finds.txt", CanCreateDirectories = true };
        if (panel.RunModal() != 1 || panel.Url?.Path is not { } path) return;
        if (Path.GetExtension(path) == "" && !File.Exists(path + (csv ? ".csv" : ".txt"))) path += csv ? ".csv" : ".txt";
        if (Saved(() => File.WriteAllText(path, csv ? FindsExport.Csv(App.Library.Finds) : FindsExport.Text(App.Library.Finds), new UTF8Encoding(true)))) Say("Exported.");
    }

    // ---- About artists ----

    /// <summary>Looks up the artist of a pick the user stays on.</summary>
    private async void Reading(Pick pick)
    {
        if (!started) return;
        await Task.Delay(600);
        if (Entry?.Pick == pick) await App.Learn([pick]);
    }

    private void LearnToday() { if (started) _ = App.Learn([.. Today.Entries.Select(entry => entry.Pick).OfType<Pick>()]); }

    /// <summary>A warning that came after the music was shown is put in the lists, and said when it is about the pick someone is on.</summary>
    internal void Learned(string? warning)
    {
        if (warning != null)
        {
            string? before = Entry?.Text;
            if (App.Library.Day(shown) is { } day) Today.Show(App.Lists.Today(day, shown));
            if (Current == Finds) ShowFinds(); else if (Current == History) ShowHistory();
            if (Entry is { Pick: { } pick } entry && entry.Text != before && AiMusic.Label(AiMusic.Of(pick, App.Library)) is { } text) Say($"{pick.ArtistName}: {text}.");
        }
        foreach (var page in Pages) page.ShowDetails();
    }

    internal async void WhereToStart()
    {
        if (starting != null || Chosen() is not { } pick) return;
        StopPreview();
        string name = pick.MainArtist ?? pick.ArtistName;
        // Not disposed here, because the window closes long after this method is done.
        var stop = new CancellationTokenSource();
        var page = new PickPage("Best-known music", App.AboutText, _ => { }, TogglePreview, StopPreview, PickMenu("Best-known music", false), null,
            [Ui.Button(PlayText, TogglePreview), Ui.Button("Open", OpenDefault), Ui.Button("Full Song or Album", OpenFull), Ui.Button("Support the Artist...", Buy), Ui.Button("Save to Finds...", SaveFind)]);
        var sheet = starting = new StartWindow(name, page, StopPreview);
        page.Show([new("Looking for their best-known music...", default, null)], true);
        Window.BeginSheet(sheet.Window, _ => { starting = null; stop.Cancel(); StopPreview(); Window.MakeFirstResponder(Current.Table); });
        sheet.Window.MakeFirstResponder(page.Table);
        string? trouble = null;
        IReadOnlyList<Pick> found = [];
        try { found = await Task.Run(() => App.Guide.WhereToStart(pick, App.Library.Choices.Lyrics, stop.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Exception) { trouble = "This could not be looked up right now. Close this window and try again in a moment."; }
        if (starting != sheet) return;
        page.Show(found.Count > 0 ? [.. found.Select(row => new PickEntry($"{row.Kind}: {row.Title}", App.Days.Today, row))] : [new(trouble ?? $"Nothing certain was found for {name}. This comes from Deezer, which does not have everyone.", default, null)], true);
        Say(found.Count > 0 ? $"{Count(PickKind.Song)} and {Count(PickKind.Album)}. Return plays a preview." : page.Entries[0].Text);

        string Count(PickKind kind) => found.Count(row => row.Kind == kind) is var count && count == 1 ? $"1 {kind.ToString().ToLowerInvariant()}" : $"{count} {kind.ToString().ToLowerInvariant()}s";
    }

    // ---- Settings and new versions ----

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

    internal async Task CheckForUpdates(bool asked)
    {
        if (checking || !asked && (DateTime.UtcNow < nextCheck || !App.Library.Choices.CheckUpdates)) return;
        checking = true;
        // Once a day, or sooner when GitHub could not be reached.
        nextCheck = DateTime.UtcNow.AddDays(1);
        try
        {
            if (asked) Say("Checking for updates.");
            var offer = await App.CheckUpdate();
            if (offer == null) { if (asked) Say($"You have the newest version, {Services.Version}."); return; }
            if (!asked && (offer.Version == told || !InFront || NSApplication.SharedApplication.ModalWindow != null || starting != null))
            {
                // Not while someone is busy. It is offered at a later look.
                if (offer.Version != told) nextCheck = DateTime.UtcNow.AddMinutes(10);
                return;
            }
            bool first = told == null && !offeredLater;
            told = offer.Version;
            if (!asked && !first) { Say($"Version {offer.Version} is available. Choose Check for Updates in the {AppInfo.Name} menu."); return; }
            if (Offer($"Version {offer.Version} is available", offer.Notes + $"\n\nThe download opens in your browser. Quit {AppInfo.Name}, open the zip and move the new app to your Applications folder. Your finds and settings are kept."))
                Write(OpenAddress(offer.Download) ? "The download opened in your browser." : "Your browser could not be opened.");
        }
        catch (SourceException)
        {
            nextCheck = DateTime.UtcNow.AddMinutes(10);
            if (asked) Say("GitHub could not be reached. Try again in a moment.");
        }
        catch (OperationCanceledException) { }
        finally { checking = false; if (!asked) offeredLater = true; }
    }
}

/// <summary>An artist's best-known songs and albums. The main window does the work, on the row selected here.</summary>
internal sealed class StartWindow
{
    private readonly NSTextField status = Ui.Note("", 560);
    internal NSWindow Window { get; }
    internal PickPage Page { get; }
    internal string Status { get => status.StringValue; set => status.StringValue = value; }

    internal StartWindow(string artist, PickPage page, Action stop)
    {
        Page = page;
        Window = new PickWindow(new(0, 0, 680, 480), NSWindowStyle.Titled | NSWindowStyle.Resizable, stop) { PreventsApplicationTerminationWhenModal = false, ContentMinSize = new(640, 400), Title = "Where to start with " + artist };
        Window.ReleaseWhenClosed(false);
        // Escape first stops a preview in the list, so closing has Command W and this button.
        var close = Ui.Button("Close", Close);
        close.KeyEquivalent = "w";
        close.KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask;
        var all = Ui.Column(Ui.Heading(Window.Title), page.View, status, close);
        Ui.Wide(all, page.View, status);
        Ui.Fill(Window.ContentView!, all);
        Ui.TabOrder(Window);
    }

    internal void Close() { Window.SheetParent?.EndSheet(Window); Window.OrderOut(null); }
}
