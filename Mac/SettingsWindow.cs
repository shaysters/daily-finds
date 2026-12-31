namespace DailyFinds;

/// <summary>A window that waits for an answer. Escape closes it without saving.</summary>
[Register("AnswerWindow")]
internal sealed class AnswerWindow(CGRect size) : NSWindow(size, NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
{
    /// <summary>For Control Tab, with true for back.</summary>
    internal Action<bool>? Turn;

    [Export("cancelOperation:")]
    public void CancelOperation(NSObject? sender) => PerformClose(sender);

    public override bool PerformKeyEquivalent(NSEvent theEvent)
    {
        if (Turn != null && theEvent.KeyCode == 48 && theEvent.ModifierFlags.HasFlag(NSEventModifierMask.ControlKeyMask)) { Turn(theEvent.ModifierFlags.HasFlag(NSEventModifierMask.ShiftKeyMask)); return true; }
        return base.PerformKeyEquivalent(theEvent);
    }

    /// <returns>True when it was closed with Finish.</returns>
    internal bool Run()
    {
        ReleaseWhenClosed(false);
        bool done = false;
        // When this does not come from a key or a click, as with VoiceOver, the wait only ends at the next event.
        void End(int code)
        {
            done = true;
            NSApplication.SharedApplication.StopModalWithCode(code);
            NSApplication.SharedApplication.PostEvent(NSEvent.OtherEvent(NSEventType.ApplicationDefined, CGPoint.Empty, 0, 0, 0, null, 0, 0, 0)!, false);
        }
        WillClose += (_, _) => { if (!done) End(0); };
        Finish = () =>
        {
            End(1);
            OrderOut(null);
        };
        PreventsApplicationTerminationWhenModal = false;
        Ui.TabOrder(this);
        Center();
        Ui.Activate();
        bool finished = NSApplication.SharedApplication.RunModalForWindow(this) == 1;
        Ui.Closed();
        return finished;
    }

    internal Action Finish { get; private set; } = () => { };
}

/// <summary>First setup and later settings. Nothing here can touch picks that are already showing.</summary>
internal sealed class SettingsWindow : IDisposable
{
    private readonly AnswerWindow window = new(new(0, 0, 660, 660)) { ContentMinSize = new(640, 600) };
    private readonly NSTabView tabs = new();
    private readonly TickModel genres, countries;
    private NSPopUpButton opening = null!;
    private NSButton atLogin = null!;
    private readonly Dictionary<int, NSView> firsts = [];
    private readonly Dictionary<SyncWay, NSButton> syncs = [];

    internal Choices Next { get; private set; }
    internal NSWindow Window => window;
    internal NSTabView Tabs => tabs;
    internal TickPage Genres { get; }
    internal TickPage Countries { get; }
    internal Action<string> Refuse;
    /// <summary>Asked when notifications are turned on. True means also open at login.</summary>
    internal Func<bool> OfferLogin = () => Ui.Ask(Ui.Box("Open at login too?", $"Notifications only appear while {AppInfo.Name} is running. It can open by itself when you log in and wait in the background.", "Open at Login", "Not Now"));

    internal SettingsWindow(Services app, Choices choices, bool first)
    {
        Next = choices;
        Refuse = text => Ui.Ask(Ui.Box(text, "", "OK"));
        window.Title = first ? "Set up " + AppInfo.Name : "Settings";
        genres = TickModel.Of(app.Genres, choices.AllGenres, choices.GenreIds);
        countries = TickModel.Of(app.Countries, choices.AllCountries, choices.CountryCodes);
        Genres = new("genres", "Family", genres);
        Countries = new("countries", "Region", countries);

        Page("Picks", [
            Ui.Heading("Each day, give me"), .. Enum.GetValues<PickKind>().Select(kind => Ui.Check(kind == PickKind.Song ? "A song" : kind == PickKind.Artist ? "An artist" : "An album", choices.Kinds.Contains(kind),
                on => Next = Next with { Kinds = [.. Enum.GetValues<PickKind>().Where(row => row == kind ? on : Next.Kinds.Contains(row))] })),
            Ui.Check(SettingsText.OnThisDay, choices.OnThisDay, on => Next = Next with { OnThisDay = on }),
            Ui.Choice("New picks come", Times, choices.NewDayAt, time => Next = Next with { NewDayAt = time }, out _),
            Ui.Heading("Surprise days"), .. Enumerable.Range(1, 7).Select(day => (DayOfWeek)(day % 7)).Select(day => Ui.Check(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day), choices.SurpriseOn.Contains(day),
                on => Next = Next with { SurpriseOn = on ? Next.SurpriseOn.Add(day) : Next.SurpriseOn.Remove(day) })),
            Ui.Note(SettingsText.SurpriseNote)]);
        Page("Genres", Genres.View);
        Page("Countries", Ui.Column(Countries.View, Ui.Check(SettingsText.Local, choices.LocalArtists, on => Next = Next with { LocalArtists = on }), Ui.Check(SettingsText.Native, choices.NativeLanguage, on => Next = Next with { NativeLanguage = on }), Ui.Note(SettingsText.CountryNote)), Countries.View);
        Page("Eras", [Ui.Heading("Music from"), .. Choices.EveryEra.Select(era => Ui.Check(SettingsText.Era(era), choices.Eras.Contains(era), on => Next = Next with { Eras = on ? Next.Eras.Add(era) : Next.Eras.Remove(era) }))]);
        Page("Music", [
            Ui.Choice("How well known", SettingsText.Popularities, choices.Popularity, value => Next = Next with { Popularity = value }, out _),
            Ui.Choice("Lyrics", SettingsText.Lyrics, choices.Lyrics, value => Next = Next with { Lyrics = value }, out _), Ui.Note(SettingsText.LyricsNote),
            Ui.Choice("AI artists", SettingsText.Ai, choices.Ai, value => Next = Next with { Ai = value }, out _), Ui.Note(SettingsText.AiNote),
            Ui.Choice(SettingsText.FreeTitle, SettingsText.Free, choices.Free, value => Next = Next with { Free = value }, out _), Ui.Note(SettingsText.FreeNote)]);
        var open = Ui.Choice("The Open command uses", [(choices.DefaultPlatform, choices.DefaultPlatform)], choices.DefaultPlatform, _ => { }, out opening);
        opening.Activated += (_, _) => Next = Next with { DefaultPlatform = opening.TitleOfSelectedItem ?? "" };
        Page("Platforms", [Ui.Heading("Platforms I use"), .. Platforms.Names.Select(name => Ui.Check(name, choices.Platforms.Contains(name), on =>
            { Next = Next with { Platforms = [.. Platforms.Names.Where(row => row == name ? on : Next.Platforms.Contains(row))] }; ListPlatforms(); })), open]);
        ListPlatforms();
        atLogin = Ui.Check("Open at login, in the background", choices.StartWithWindows, on => Next = Next with { StartWithWindows = on });
        List<NSView> last = [
            Ui.Check("Show a notification when the day's new picks come", choices.Notify, Notify),
            Ui.Choice(SettingsText.ClosingTitle, SettingsText.Closings, choices.Closing, value => Next = Next with { Closing = value }, out _), atLogin,
            Ui.Check("Check for updates by itself", choices.CheckUpdates, on => Next = Next with { CheckUpdates = on }), Ui.Check("Show my listening streak in History", choices.ShowStreak, on => Next = Next with { ShowStreak = on }),
            Ui.Choice("Appearance", [(AppearanceMode.System, "Same as the Mac"), (AppearanceMode.Light, "Light"), (AppearanceMode.Dark, "Dark")], choices.Appearance, value => Next = Next with { Appearance = value }, out _)];
        if (!first) last.Add(Ui.Button("Never Again List...", () => new BlockedWindow(app.Library).Run()));
        Page("App", [.. last]);
        if (first)
        {
            foreach (var (way, text) in SyncPage.SetupWays(app.Syncing.Google.Available, app.Syncing.Code.Available)) syncs[way] = Ui.Check(text, false);
            Page("Sync", [Ui.Note(SyncPage.SetupWhy), Ui.Heading(SyncPage.SetupTitle), .. syncs.Values, Ui.Note(SyncPage.SetupAfter)]);
        }

        var ok = Ui.Button(first ? "Start" : "Save", Accept);
        ok.KeyEquivalent = "\r";
        var note = Ui.Note(first ? "Choose what you want each day, or press Return to start with everything. You can change this later in Settings." : SettingsText.StartsNext, 600);
        var all = Ui.Column(note, tabs, Ui.Row(ok, Ui.Button(first ? "Quit" : "Cancel", () => window.PerformClose(null))));
        Ui.Wide(all, note, tabs);
        Ui.Fill(window.ContentView!, all);
        window.Turn = back => tabs.SelectAt(Wrapped((int)tabs.IndexOf(tabs.Selected), back, (int)tabs.Count));
        window.InitialFirstResponder = tabs;
        tabs.DidSelect += (_, _) => window.RecalculateKeyViewLoop();
        Ui.TabOrder(window);
    }

    /// <summary>After the last page comes the first one.</summary>
    internal static int Wrapped(int at, bool back, int count) => (at + (back ? count - 1 : 1)) % count;

    private static (TimeOnly, string)[] Times => [.. Enumerable.Range(0, 48).Select(half => new TimeOnly(half / 2, half % 2 * 30)).Select(time => (time, time == TimeOnly.MinValue ? "At midnight, your time" : "At " + time.ToString("t")))];

    private void Notify(bool on)
    {
        Next = Next with { Notify = on };
        if (!on || Next.StartWithWindows || !OfferLogin()) return;
        Next = Next with { StartWithWindows = true };
        atLogin.State = NSCellStateValue.On;
    }

    private void ListPlatforms()
    {
        if (!Next.Platforms.Contains(Next.DefaultPlatform)) Next = Next with { DefaultPlatform = Next.Platforms.Count > 0 ? Next.Platforms[0] : "" };
        opening.RemoveAllItems();
        foreach (string platform in Next.Platforms) opening.AddItem(platform);
        opening.Enabled = Next.Platforms.Count > 0;
        if (Next.DefaultPlatform != "") opening.SelectItem(Next.DefaultPlatform);
    }

    private void Page(string title, NSView[] parts)
    {
        if (parts.OfType<NSButton>().FirstOrDefault() is { } first) firsts[(int)tabs.Count] = first;
        // Longer pages scroll, from the top.
        var column = Ui.Column(parts);
        var body = new TopView();
        Ui.Fill(body, column, 12);
        var scroll = new NSScrollView { HasVerticalScroller = true, DrawsBackground = false, DocumentView = body };
        body.TranslatesAutoresizingMaskIntoConstraints = false;
        body.WidthAnchor.ConstraintEqualTo(scroll.ContentView.WidthAnchor).Active = true;
        body.TopAnchor.ConstraintEqualTo(scroll.ContentView.TopAnchor).Active = true;
        body.LeadingAnchor.ConstraintEqualTo(scroll.ContentView.LeadingAnchor).Active = true;
        tabs.Add(new NSTabViewItem { Label = title, View = scroll });
    }

    private void Page(string title, NSStackView column, NSView? wide = null)
    {
        var body = new NSView();
        Ui.Fill(body, column, 12);
        if (wide != null) Ui.Wide(column, wide);
        tabs.Add(new NSTabViewItem { Label = title, View = body });
    }

    /// <summary>The ways of syncing to connect after the setup.</summary>
    internal IReadOnlyList<SyncWay> SyncResult => [.. syncs.Where(row => row.Value.State == NSCellStateValue.On).Select(row => row.Key)];

    /// <summary>The choices with what is ticked in the two long lists.</summary>
    internal Choices Result => Next with
    {
        AllGenres = genres.All, GenreIds = genres.All ? [] : [.. genres.Chosen], AllCountries = countries.All, CountryCodes = countries.All ? [] : [.. countries.Chosen]
    };

    internal void Accept()
    {
        var result = Result;
        if (result.Problem is { } problem)
        {
            Refuse(problem);
            int page = result.Kinds.Count == 0 ? 0 : !result.AllGenres && result.GenreIds.IsEmpty ? 1 : !result.AllCountries && result.CountryCodes.IsEmpty ? 2 : result.Eras.IsEmpty ? 3 : 5;
            tabs.SelectAt(page);
            window.MakeFirstResponder(page == 1 ? Genres.SearchField : page == 2 ? Countries.SearchField : firsts[page]);
            return;
        }
        window.Finish();
    }

    internal Choices? Run() => window.Run() ? Result : null;
    public void Dispose() => window.Dispose();
}

/// <summary>Its content starts at the top, so a long page opens on its first line.</summary>
[Register("TopView")]
internal sealed class TopView : NSView
{
    public override bool IsFlipped => true;
}
