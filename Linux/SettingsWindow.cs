namespace DailyFinds;

/// <summary>First setup and later settings. Nothing here can touch picks that are already showing.</summary>
internal sealed class SettingsWindow : IDisposable
{
    private readonly Dialog window;
    private readonly bool first;
    private readonly TickModel genres, countries;
    private readonly ComboBoxText opening;
    private readonly CheckButton atLogin;
    private readonly Dictionary<int, Widget> firsts = [];
    private bool listing;
    private readonly Dictionary<SyncWay, CheckButton> syncs = [];

    internal Choices Next { get; private set; }
    internal Dialog Window => window;
    internal Notebook Tabs { get; } = new() { Scrollable = true };
    internal TickPage Genres { get; }
    internal TickPage Countries { get; }
    internal Action<string> Refuse = text => Ui.Ask(text, "", "&OK");
    /// <summary>Asked when notifications are turned on. True means also open at login.</summary>
    internal Func<bool> OfferLogin = () => Ui.Ask("Open at login too?", $"Notifications only appear while {AppInfo.Name} is running. It can open by itself when you log in and wait in the background.", "Open at &Login", "&Not Now");

    internal SettingsWindow(Services app, Choices choices, bool first)
    {
        // What is really there, because the desktop has its own list of what opens at login.
        Next = choices = choices with { StartWithWindows = choices.StartWithWindows && File.Exists(Desktop.LoginFile) };
        this.first = first;
        window = new() { Title = first ? "Set up " + AppInfo.Name : "Settings", TransientFor = Ui.Front, Modal = true };
        window.SetDefaultSize(680, 640);
        genres = TickModel.Of(app.Genres, choices.AllGenres, choices.GenreIds);
        countries = TickModel.Of(app.Countries, choices.AllCountries, choices.CountryCodes);
        Genres = new("genres", "&Family", genres);
        Countries = new("countries", "&Region", countries);

        Page("Picks", [
            Ui.Heading("Each day, give me"), .. Enum.GetValues<PickKind>().Select(kind => Ui.Check(kind == PickKind.Song ? "A song" : kind == PickKind.Artist ? "An artist" : "An album", choices.Kinds.Contains(kind),
                on => Next = Next with { Kinds = [.. Enum.GetValues<PickKind>().Where(row => row == kind ? on : Next.Kinds.Contains(row))] })),
            Ui.Check(SettingsText.OnThisDay, choices.OnThisDay, on => Next = Next with { OnThisDay = on }),
            Ui.Choice("&New picks come", Times, choices.NewDayAt, time => Next = Next with { NewDayAt = time }, out _),
            Ui.Heading("Surprise days"), .. Enumerable.Range(1, 7).Select(day => (DayOfWeek)(day % 7)).Select(day => Ui.Check("Surprise on " + System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day), choices.SurpriseOn.Contains(day),
                on => Next = Next with { SurpriseOn = on ? Next.SurpriseOn.Add(day) : Next.SurpriseOn.Remove(day) })),
            Ui.Note(SettingsText.SurpriseNote)]);
        Page("Genres", Genres.View, Genres.SearchField);
        var places = Ui.Column(Countries.View, Ui.Check(SettingsText.Local, choices.LocalArtists, on => Next = Next with { LocalArtists = on }), Ui.Check(SettingsText.Native, choices.NativeLanguage, on => Next = Next with { NativeLanguage = on }), Ui.Note(SettingsText.CountryNote));
        Ui.Grow(places, Countries.View);
        Page("Countries", places, Countries.SearchField);
        Page("Eras", [Ui.Heading("Music from"), .. Choices.EveryEra.Select(era => Ui.Check(SettingsText.Era(era), choices.Eras.Contains(era), on => Next = Next with { Eras = on ? Next.Eras.Add(era) : Next.Eras.Remove(era) }))]);
        Page("Music", [
            Ui.Choice("How &well known", SettingsText.Popularities, choices.Popularity, value => Next = Next with { Popularity = value }, out _),
            Ui.Choice("&Lyrics", SettingsText.Lyrics, choices.Lyrics, value => Next = Next with { Lyrics = value }, out _), Ui.Note(SettingsText.LyricsNote),
            Ui.Choice("&AI artists", SettingsText.Ai, choices.Ai, value => Next = Next with { Ai = value }, out _), Ui.Note(SettingsText.AiNote),
            Ui.Choice("&Free-to-use music", SettingsText.Free, choices.Free, value => Next = Next with { Free = value }, out _), Ui.Note(SettingsText.FreeNote)]);
        var open = Ui.Choice("The &Open command uses", [("", "")], "", _ => { }, out opening);
        opening.Changed += (_, _) => { if (!listing && opening.ActiveText is { } name) Next = Next with { DefaultPlatform = name }; };
        Page("Platforms", [Ui.Heading("Platforms I use"), .. Platforms.Names.Select(name => Ui.Check(name, choices.Platforms.Contains(name), on =>
            { Next = Next with { Platforms = [.. Platforms.Names.Where(row => row == name ? on : Next.Platforms.Contains(row))] }; ListPlatforms(); })), open]);
        ListPlatforms();
        atLogin = Ui.Check("Open at &login, in the background", choices.StartWithWindows, on => Next = Next with { StartWithWindows = on });
        List<Widget> last = [
            Ui.Check("Show a &notification when the day's new picks come", choices.Notify, Notify),
            Ui.Choice(SettingsText.ClosingTitle, SettingsText.Closings, choices.Closing, value => Next = Next with { Closing = value }, out _), atLogin,
            Ui.Check("Check for &updates by itself", choices.CheckUpdates, on => Next = Next with { CheckUpdates = on }), Ui.Check("Show my listening strea&k in History", choices.ShowStreak, on => Next = Next with { ShowStreak = on }),
            Ui.Choice("&Appearance", [(AppearanceMode.System, "Same as the desktop"), (AppearanceMode.Light, "Light"), (AppearanceMode.Dark, "Dark")], choices.Appearance, value => Next = Next with { Appearance = value }, out _)];
        if (!first) last.Add(Ui.Button("Never Again L&ist...", () => new BlockedWindow(app.Library).Run()));
        Page("App", [.. last]);
        if (first)
        {
            foreach (var (way, text) in SyncPage.SetupWays(app.Syncing.Google.Available, app.Syncing.Code.Available)) syncs[way] = Ui.Check(text, false);
            Page("Sync", [Ui.Note(SyncPage.SetupWhy), Ui.Heading(SyncPage.SetupTitle), .. syncs.Values, Ui.Note(SyncPage.SetupAfter)]);
        }

        var all = Ui.Column(Ui.Note(first ? "Choose what you want each day, or press Enter to start with everything. There are more pages: Control Tab goes to the next one. You can change this later in Settings." : SettingsText.StartsNext), Tabs);
        Ui.Grow(all, Tabs);
        ((Box)window.ContentArea).PackStart(all, true, true, 0);
        window.KeyPressEvent += Pressed;

        [GLib.ConnectBefore]
        void Pressed(object sender, KeyPressEventArgs args) { if (Turned(Tabs, args.Event)) args.RetVal = true; }
    }

    /// <summary>Control Tab goes to the next page, and Control Shift Tab back.</summary>
    internal static bool Turned(Notebook tabs, Gdk.EventKey key)
    {
        if (!key.State.HasFlag(Gdk.ModifierType.ControlMask) || key.Key is not (Gdk.Key.Tab or Gdk.Key.ISO_Left_Tab)) return false;
        tabs.CurrentPage = Wrapped(tabs.CurrentPage, key.State.HasFlag(Gdk.ModifierType.ShiftMask) || key.Key == Gdk.Key.ISO_Left_Tab, tabs.NPages);
        // On the tab itself, so that Orca says which page this is.
        tabs.GrabFocus();
        return true;
    }

    /// <summary>After the last page comes the first one.</summary>
    internal static int Wrapped(int at, bool back, int count) => (at + (back ? count - 1 : 1)) % count;

    private static (TimeOnly, string)[] Times => [.. Enumerable.Range(0, 48).Select(half => new TimeOnly(half / 2, half % 2 * 30)).Select(time => (time, time == TimeOnly.MinValue ? "At midnight, your time" : "At " + time.ToString("t")))];

    private void Notify(bool on)
    {
        Next = Next with { Notify = on };
        if (!on || Next.StartWithWindows || !OfferLogin()) return;
        Next = Next with { StartWithWindows = true };
        atLogin.Active = true;
    }

    private void ListPlatforms()
    {
        listing = true;
        if (!Next.Platforms.Contains(Next.DefaultPlatform)) Next = Next with { DefaultPlatform = Next.Platforms.Count > 0 ? Next.Platforms[0] : "" };
        opening.RemoveAll();
        foreach (string platform in Next.Platforms) opening.AppendText(platform);
        opening.Sensitive = Next.Platforms.Count > 0;
        opening.Active = Next.Platforms.ToList().IndexOf(Next.DefaultPlatform);
        listing = false;
    }

    private void Page(string title, Widget[] parts)
    {
        if (parts.OfType<CheckButton>().FirstOrDefault() is { } box) firsts[Tabs.NPages] = box;
        // Longer pages scroll.
        var column = Ui.Column(parts);
        column.BorderWidth = 12;
        Tabs.AppendPage(new ScrolledWindow { Child = column, HscrollbarPolicy = PolicyType.Never, ShadowType = ShadowType.None }, new Label(title));
    }

    private void Page(string title, Box column, Widget start)
    {
        firsts[Tabs.NPages] = start;
        column.BorderWidth = 12;
        Tabs.AppendPage(column, new Label(title));
    }

    /// <summary>The ways of syncing to connect after the setup.</summary>
    internal IReadOnlyList<SyncWay> SyncResult => [.. syncs.Where(row => row.Value.Active).Select(row => row.Key)];

    /// <summary>The choices with what is ticked in the two long lists.</summary>
    internal Choices Result => Next with
    {
        AllGenres = genres.All, GenreIds = genres.All ? [] : [.. genres.Chosen], AllCountries = countries.All, CountryCodes = countries.All ? [] : [.. countries.Chosen]
    };

    /// <summary>Goes to what is still missing, if anything is.</summary>
    internal bool Accept()
    {
        var result = Result;
        if (result.Problem is not { } problem) return true;
        Refuse(problem);
        int page = result.Kinds.Count == 0 ? 0 : !result.AllGenres && result.GenreIds.IsEmpty ? 1 : !result.AllCountries && result.CountryCodes.IsEmpty ? 2 : result.Eras.IsEmpty ? 3 : 5;
        Tabs.CurrentPage = page;
        firsts[page].GrabFocus();
        return false;
    }

    internal Choices? Run()
    {
        window.AddButton(Ui.Keyed(first ? "&Quit" : "&Cancel"), ResponseType.Cancel);
        window.AddButton(Ui.Keyed(first ? "&Start" : "&Save"), ResponseType.Accept);
        window.DefaultResponse = ResponseType.Accept;
        window.ContentArea.BorderWidth = 12;
        window.ContentArea.ShowAll();
        firsts[0].GrabFocus();
        Ui.Opened(window);
        try
        {
            while (window.Run() == (int)ResponseType.Accept) if (Accept()) return Result;
            return null;
        }
        finally { Ui.Gone(window); window.Hide(); }
    }

    public void Dispose() => Ui.Finish(window);
}
