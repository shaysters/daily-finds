namespace DailyFinds;

/// <summary>First setup and later settings. Nothing here can touch picks that are already showing.</summary>
internal sealed class SettingsDialog : ChoiceDialog
{
    internal const string StartsNext = "Changes start with your next new picks. Today's picks stay as they are.";
    internal const string AiNote = "Warnings come from community lists, MusicBrainz and Soul Over AI. They can be wrong, and some AI music has no warning.";
    internal const string LyricsNote = "With an \"only\" choice, music with no label is left out. Labels come from Deezer and Apple and can be wrong.";

    internal const string SurpriseNote = "On a surprise day, every pick comes from genres you did not choose. If every genre is ticked, there is nothing left to surprise you with.";
    internal const string CountryNote = "Some countries have regions under them. A country covers the music of all its regions, so to hear only a region, tick it without its country. Local artists often have no genre listed, so they mostly come up when every genre is ticked. The language is the one the song or album is titled in. Well known leaves local artists out. Radio hits only come from US charts, so these choices do not apply to them.";

    private static readonly (Popularity Value, string Text)[] PopularityTexts =
    [
        (Popularity.Balanced, "&Balanced: anything at all"), (Popularity.HiddenGems, "&Hidden gems: music few people play"),
        (Popularity.WellKnown, "&Well known: music many people play"), (Popularity.RadioHits, "&Radio hits: songs from the yearly US charts")
    ];

    private readonly Choices before;
    internal Dictionary<PickKind, CheckBox> Kinds { get; } = [];
    internal Dictionary<int, CheckBox> Eras { get; } = [];
    internal Dictionary<string, CheckBox> PlatformBoxes { get; } = [];
    internal Dictionary<Popularity, RadioButton> PopularityButtons { get; } = [];
    internal Dictionary<LyricsChoice, RadioButton> LyricsButtons { get; } = [];
    internal Dictionary<AiChoice, RadioButton> AiButtons { get; } = [];
    internal TickTree Genres { get; }
    internal TickTree Countries { get; }
    internal Dictionary<DayOfWeek, CheckBox> Surprise { get; } = [];
    internal CheckBox Local { get; }
    internal CheckBox Native { get; }
    internal CheckBox Streak { get; }
    internal CheckBox Notify { get; }
    internal CheckBox StartWithWindows { get; }
    internal CheckBox CheckUpdates { get; }
    internal CheckBox InstallUpdates { get; }
    internal RadioButton AtMidnight { get; } = Ui.Radio("At &midnight, your time");
    internal RadioButton AtTime { get; } = Ui.Radio("At a time I &choose");
    internal ComboBox NewDayAt { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Time for new picks", Width = 140 };
    internal ComboBox DefaultPlatform { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Platform used by the Open command", Width = 200 };
    internal ComboBox Appearance { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Appearance", Width = 200 };
    internal PageTabs Tabs { get; } = new() { AccessibleName = "Settings pages" };

    /// <summary>Asked when notifications are turned on. True means also start with Windows.</summary>
    internal Func<bool> OfferStartup;
    internal Choices Result { get; private set; }

    internal SettingsDialog(Choices choices, GenreCatalogue catalogue, CountryCatalogue countries, bool firstRun, Action? showBlocked = null)
        : base(firstRun ? "Set up " + AppInfo.Name : "Settings", new(720, 520))
    {
        before = Result = choices;
        OfferStartup = () => MessageBox.Show(this, $"Notifications only appear while {AppInfo.Name} is running. Start it with Windows, out of the way in the notification area?",
            AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        foreach (var kind in Enum.GetValues<PickKind>()) Kinds[kind] = Ui.Check(kind switch { PickKind.Song => "A &song", PickKind.Artist => "An &artist", _ => "An a&lbum" }, choices.Kinds.Contains(kind));
        foreach (int day in Enumerable.Range(1, 7))
        {
            var on = (DayOfWeek)(day % 7);
            Surprise[on] = Ui.Check(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(on), choices.SurpriseOn.Contains(on));
        }
        Local = Ui.Check("Include &local artists, little known outside their area", choices.LocalArtists);
        Native = Ui.Check("Only music in the country's own lan&guages", choices.NativeLanguage);
        Countries = TickTree.Of(countries, choices.AllCountries, choices.CountryCodes);
        foreach (int era in Choices.EveryEra) Eras[era] = Ui.Check(era == 0 ? "Before 1950" : $"{era}s", choices.Eras.Contains(era));
        foreach (var (value, text) in PopularityTexts) PopularityButtons[value] = Ui.Radio(text, choices.Popularity == value);
        foreach (var (value, text) in new[] { (LyricsChoice.Any, "&Any songs"), (LyricsChoice.NonExplicitOnly, "&Non-explicit songs only"), (LyricsChoice.ExplicitOnly, "&Explicit songs only") })
        {
            LyricsButtons[value] = Ui.Radio(text, choices.Lyrics == value);
            LyricsButtons[value].AccessibleDescription = value == LyricsChoice.Any ? null : LyricsNote;
        }
        foreach (var (value, text) in new[] { (AiChoice.Warn, "&Include them, with a warning before the name"), (AiChoice.LeaveOut, "&Leave them out, also when it is not certain") })
        {
            AiButtons[value] = Ui.Radio(text, choices.Ai == value);
            AiButtons[value].AccessibleDescription = AiNote;
        }
        foreach (string platform in Platforms.Names)
        {
            var box = PlatformBoxes[platform] = Ui.Check(platform, choices.Platforms.Contains(platform));
            box.CheckedChanged += (_, _) => ListPlatforms((string?)DefaultPlatform.SelectedItem);
        }
        ListPlatforms(choices.DefaultPlatform);
        Genres = TickTree.Of(catalogue, choices.AllGenres, choices.GenreIds);
        Notify = Ui.Check("Show a &notification when the day's new picks come", choices.Notify);
        StartWithWindows = Ui.Check("Start with &Windows, in the notification area", choices.StartWithWindows);
        for (int half = 0; half < 48; half++) NewDayAt.Items.Add(new TimeItem(new TimeOnly(half / 2, half % 2 * 30)));
        // Nine in the morning is only a first suggestion.
        bool midnight = choices.NewDayAt == TimeOnly.MinValue;
        NewDayAt.SelectedIndex = midnight ? 18 : choices.NewDayAt.Hour * 2 + choices.NewDayAt.Minute / 30;
        (midnight ? AtMidnight : AtTime).Checked = true;
        NewDayAt.Enabled = AtTime.Checked;
        AtTime.CheckedChanged += (_, _) => NewDayAt.Enabled = AtTime.Checked;
        Notify.CheckedChanged += (_, _) => { if (Notify.Checked && !StartWithWindows.Checked && OfferStartup()) StartWithWindows.Checked = true; };
        CheckUpdates = Ui.Check("Check for &updates by itself", choices.CheckUpdates);
        InstallUpdates = Ui.Check("&Install updates without asking, after I close the window", choices.InstallUpdates);
        InstallUpdates.Enabled = CheckUpdates.Checked;
        CheckUpdates.CheckedChanged += (_, _) => InstallUpdates.Enabled = CheckUpdates.Checked;
        Streak = Ui.Check("Show my listening strea&k in History", choices.ShowStreak);
        Appearance.Items.AddRange(["Same as Windows", "Light", "Dark"]);
        Appearance.SelectedIndex = (int)choices.Appearance;

        Page("Picks", Ui.Column(Ui.Group("Each day, give me", [.. Kinds.Values]), Ui.Group("When should new picks come?", AtMidnight, AtTime, NewDayAt), Ui.Group("Surprise days", [.. Surprise.Values]), Ui.Label(SurpriseNote)));
        Page("Genres", Genres);
        Page("Countries", Ui.Stack(Countries, Countries, Local, Native, Ui.Label(CountryNote)));
        Page("Eras", Ui.Column(Ui.Group("Music from", [.. Eras.Values])));
        Page("Music", Ui.Column(Ui.Group("How well known", [.. PopularityTexts.Select(row => PopularityButtons[row.Value])]), Ui.Group("Lyrics", [.. LyricsButtons.Values]), Ui.Label(LyricsNote), Ui.Group("AI artists", [.. AiButtons.Values]), Ui.Label(AiNote)));
        Page("Platforms", Ui.Column(Ui.Group("Platforms I use", [.. PlatformBoxes.Values]), Ui.Label("The &Open command uses:"), DefaultPlatform));
        var app = new List<Control> { Notify, StartWithWindows, CheckUpdates, InstallUpdates, Streak, Ui.Label("App&earance, from the next start:"), Appearance };
        if (showBlocked != null) app.Add(Ui.Button("Never a&gain list...", showBlocked));
        Page("App", Ui.Column([.. app]));

        string intro = firstRun ? "Choose what you want each day, or press Enter to start with everything. You can change this later in Settings." : StartsNext;
        var note = new TextBox { Text = intro, ReadOnly = true, BorderStyle = BorderStyle.None, AccessibleName = firstRun ? "Welcome" : "Note", TabStop = true };
        AccessibleDescription = intro;
        Controls.Add(Ui.Stack(Tabs, note, Tabs, Ui.Row(Ok, Cancel)));
        if (firstRun) { Ok.Text = "Start"; Cancel.Text = "Close"; }
        Shown += (_, _) => Tabs.Focus();
    }

    private sealed record TimeItem(TimeOnly Time) { public override string ToString() => Time.ToString("t"); }

    private void Page(string title, Control body) => Tabs.TabPages.Add(new TabPage(title) { Controls = { body }, UseVisualStyleBackColor = true });

    private void ListPlatforms(string? keep)
    {
        DefaultPlatform.Items.Clear();
        foreach (var (platform, box) in PlatformBoxes) if (box.Checked) DefaultPlatform.Items.Add(platform);
        DefaultPlatform.SelectedItem = keep;
        if (DefaultPlatform.SelectedIndex < 0 && DefaultPlatform.Items.Count > 0) DefaultPlatform.SelectedIndex = 0;
    }

    /// <summary>What still needs choosing, with the page and control to go to.</summary>
    internal (string Text, int Page, Control Control)? Missing() =>
        Kinds.Values.All(box => !box.Checked) ? ("Choose at least one of song, artist or album.", 0, Kinds[PickKind.Song]) :
        !Genres.Chosen.Any() ? ("Choose at least one genre.", 1, Genres.Search) :
        !Countries.Chosen.Any() ? ("Choose at least one country.", 2, Countries.Search) :
        Eras.Values.All(box => !box.Checked) ? ("Choose at least one era.", 3, Eras[0]) :
        PlatformBoxes.Values.All(box => !box.Checked) ? ("Choose at least one platform.", 5, PlatformBoxes[Platforms.Names[0]]) : null;

    internal bool TryAccept()
    {
        if (Missing() != null) return false;
        bool all = Genres.All;
        Result = before with
        {
            Kinds = [.. Kinds.Where(pair => pair.Value.Checked).Select(pair => pair.Key)], AllGenres = all, GenreIds = all ? [] : [.. Genres.Chosen],
            Eras = [.. Eras.Where(pair => pair.Value.Checked).Select(pair => pair.Key)],
            Popularity = PopularityButtons.First(pair => pair.Value.Checked).Key, Lyrics = LyricsButtons.First(pair => pair.Value.Checked).Key, Ai = AiButtons.First(pair => pair.Value.Checked).Key,
            SurpriseOn = [.. Surprise.Where(pair => pair.Value.Checked).Select(pair => pair.Key)],
            AllCountries = Countries.All, CountryCodes = Countries.All ? [] : [.. Countries.Chosen], LocalArtists = Local.Checked, NativeLanguage = Native.Checked, Platforms = [.. PlatformBoxes.Where(pair => pair.Value.Checked).Select(pair => pair.Key)],
            DefaultPlatform = (string)DefaultPlatform.SelectedItem!, ShowStreak = Streak.Checked, Notify = Notify.Checked,
            CheckUpdates = CheckUpdates.Checked, InstallUpdates = CheckUpdates.Checked && InstallUpdates.Checked,
            NewDayAt = AtTime.Checked ? ((TimeItem)NewDayAt.SelectedItem!).Time : TimeOnly.MinValue, StartWithWindows = StartWithWindows.Checked, Appearance = (AppearanceMode)Appearance.SelectedIndex
        };
        return true;
    }

    protected override bool Accept()
    {
        if (TryAccept()) return true;
        var (text, page, control) = Missing()!.Value;
        MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        Tabs.SelectedIndex = page;
        control.Focus();
        return false;
    }
}
