namespace DailyFinds;

/// <summary>First setup and later settings. Nothing here can touch picks that are already showing.</summary>
internal sealed class SettingsDialog : ChoiceDialog
{
    internal static string StartsNext => SettingsText.StartsNext;
    internal static string AiNote => SettingsText.AiNote;
    internal static string LyricsNote => SettingsText.LyricsNote;

    internal static string SurpriseNote => SettingsText.SurpriseNote;
    internal static string CountryNote => SettingsText.CountryNote;

    private readonly Choices before;
    internal Dictionary<PickKind, CheckBox> Kinds { get; } = [];
    internal CheckBox OnThisDay { get; }
    internal Dictionary<int, CheckBox> Eras { get; } = [];
    internal Dictionary<string, CheckBox> PlatformBoxes { get; } = [];
    internal Dictionary<Popularity, RadioButton> PopularityButtons { get; } = [];
    internal Dictionary<LyricsChoice, RadioButton> LyricsButtons { get; } = [];
    internal Dictionary<AiChoice, RadioButton> AiButtons { get; } = [];
    internal Dictionary<FreeChoice, RadioButton> FreeButtons { get; } = [];
    internal Dictionary<OnClose, RadioButton> ClosingButtons { get; } = [];
    internal Dictionary<SyncWay, CheckBox> SyncBoxes { get; } = [];
    /// <summary>What to connect once setup is done.</summary>
    internal IReadOnlyList<SyncWay> SyncResult => [.. SyncBoxes.Where(pair => pair.Value.Checked).Select(pair => pair.Key)];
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
    internal RadioButton AtMidnight { get; } = Ui.Radio(Words.Of("At &midnight, your time"));
    internal RadioButton AtTime { get; } = Ui.Radio(Words.Of("At a time I &choose"));
    internal ComboBox NewDayAt { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = Words.Of("Time for new picks"), Width = 140 };
    internal ComboBox DefaultPlatform { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = Words.Of("Platform used by the Open command"), Width = 200 };
    internal ComboBox Appearance { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = Words.Of("Appearance"), Width = 200 };
    internal ComboBox LanguageBox { get; } = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = Words.Of("Language"), Width = 200 };
    internal Language LanguageResult => languages[LanguageBox.SelectedIndex];
    private readonly IReadOnlyList<Language> languages;
    internal PageTabs Tabs { get; } = new() { AccessibleName = Words.Of("Settings pages") };

    /// <summary>Asked when notifications are turned on. True means also start with Windows.</summary>
    internal Func<bool> OfferStartup;
    internal Choices Result { get; private set; }

    internal SettingsDialog(Choices choices, GenreCatalogue catalogue, CountryCatalogue countries, bool firstRun, Action? showBlocked = null, IReadOnlyList<Language>? languages = null, Language? language = null, bool googleWorks = false)
        : base(firstRun ? Words.Of("Set up Daily Finds") : Words.Of("Settings"), new(720, 520))
    {
        before = Result = choices;
        this.languages = languages ?? [Language.English];
        LanguageBox.Items.AddRange([.. this.languages.Select(row => row.Name)]);
        LanguageBox.SelectedIndex = Math.Max(0, this.languages.ToList().FindIndex(row => row.Code == (language ?? Words.Now).Code));
        OfferStartup = () => MessageBox.Show(this, Words.Of("Notifications only appear while Daily Finds is running. Start it with Windows, out of the way in the notification area?"),
            AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        foreach (var kind in Enum.GetValues<PickKind>()) Kinds[kind] = Ui.Check(kind switch { PickKind.Song => Words.Of("A &song"), PickKind.Artist => Words.Of("An &artist"), _ => Words.Of("An a&lbum") }, choices.Kinds.Contains(kind));
        OnThisDay = Ui.Check(SettingsText.OnThisDay, choices.OnThisDay);
        foreach (int day in Enumerable.Range(1, 7))
        {
            var on = (DayOfWeek)(day % 7);
            Surprise[on] = Ui.Check(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(on), choices.SurpriseOn.Contains(on));
        }
        Local = Ui.Check(SettingsText.Local, choices.LocalArtists);
        Native = Ui.Check(SettingsText.Native, choices.NativeLanguage);
        Countries = TickTree.Of(countries, choices.AllCountries, choices.CountryCodes);
        foreach (int era in Choices.EveryEra) Eras[era] = Ui.Check(SettingsText.Era(era), choices.Eras.Contains(era));
        foreach (var (value, text) in SettingsText.Closings) ClosingButtons[value] = Ui.Radio(text, choices.Closing == value);
        foreach (var (value, text) in SettingsText.Popularities) PopularityButtons[value] = Ui.Radio(text, choices.Popularity == value);
        foreach (var (value, text) in SettingsText.Lyrics)
        {
            LyricsButtons[value] = Ui.Radio(text, choices.Lyrics == value);
            LyricsButtons[value].AccessibleDescription = value == LyricsChoice.Any ? null : LyricsNote;
        }
        foreach (var (value, text) in SettingsText.Free)
        {
            FreeButtons[value] = Ui.Radio(text, choices.Free == value);
            FreeButtons[value].AccessibleDescription = value == FreeChoice.LeaveOut ? null : SettingsText.FreeNote;
        }
        foreach (var (value, text) in SettingsText.Ai)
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
        Notify = Ui.Check(Words.Of("Show a &notification when the day's new picks come"), choices.Notify);
        StartWithWindows = Ui.Check(Words.Of("Start with &Windows, in the notification area"), choices.StartWithWindows);
        for (int half = 0; half < 48; half++) NewDayAt.Items.Add(new TimeItem(new TimeOnly(half / 2, half % 2 * 30)));
        // Nine in the morning is only a first suggestion.
        bool midnight = choices.NewDayAt == TimeOnly.MinValue;
        NewDayAt.SelectedIndex = midnight ? 18 : choices.NewDayAt.Hour * 2 + choices.NewDayAt.Minute / 30;
        (midnight ? AtMidnight : AtTime).Checked = true;
        NewDayAt.Enabled = AtTime.Checked;
        AtTime.CheckedChanged += (_, _) => NewDayAt.Enabled = AtTime.Checked;
        Notify.CheckedChanged += (_, _) => { if (Notify.Checked && !StartWithWindows.Checked && OfferStartup()) StartWithWindows.Checked = true; };
        CheckUpdates = Ui.Check(Words.Of("Check for &updates by itself"), choices.CheckUpdates);
        InstallUpdates = Ui.Check(Words.Of("&Install updates without asking, after I close the window"), choices.InstallUpdates);
        InstallUpdates.Enabled = CheckUpdates.Checked;
        CheckUpdates.CheckedChanged += (_, _) => InstallUpdates.Enabled = CheckUpdates.Checked;
        Streak = Ui.Check(Words.Of("Show my listening strea&k in History"), choices.ShowStreak);
        Appearance.Items.AddRange([Words.Of("Same as Windows"), Words.Of("Light"), Words.Of("Dark")]);
        Appearance.SelectedIndex = (int)choices.Appearance;

        Page(Words.Of("Picks"), Ui.Column(Ui.Group(Words.Of("Each day, give me"), [.. Kinds.Values, OnThisDay]), Ui.Group(Words.Of("When should new picks come?"), AtMidnight, AtTime, NewDayAt), Ui.Group(Words.Of("Surprise days"), [.. Surprise.Values]), Ui.Label(SurpriseNote)));
        Page(Words.Of("Genres"), Genres);
        Page(Words.Of("Countries"), Ui.Stack(Countries, Countries, Local, Native, Ui.Label(CountryNote)));
        Page(Words.Of("Eras"), Ui.Column(Ui.Group(Words.Of("Music from"), [.. Eras.Values])));
        Page(Words.Of("Music"), Ui.Column(Ui.Group(Words.Of("How well known"), [.. SettingsText.Popularities.Select(row => PopularityButtons[row.Value])]), Ui.Group(Words.Of("Lyrics"), [.. LyricsButtons.Values]), Ui.Label(LyricsNote), Ui.Group(Words.Of("AI artists"), [.. AiButtons.Values]), Ui.Label(AiNote), Ui.Group(SettingsText.FreeTitle, [.. FreeButtons.Values]), Ui.Label(SettingsText.FreeNote)));
        Page(Words.Of("Platforms"), Ui.Column(Ui.Group(Words.Of("Platforms I use"), [.. PlatformBoxes.Values]), Ui.Label(Words.Of("The &Open command uses:")), DefaultPlatform));
        var app = new List<Control> { Notify, Ui.Group(SettingsText.ClosingTitle, [.. ClosingButtons.Values]), StartWithWindows, CheckUpdates, InstallUpdates, Streak, Ui.Label(Words.Of("App&earance, from the next start:")), Appearance };
        if (!firstRun && this.languages.Count > 1) app.AddRange([Ui.Label(Words.Of("Lan&guage, from the next start:")), LanguageBox]);
        if (showBlocked != null) app.Add(Ui.Button(Words.Of("Never a&gain list..."), showBlocked));
        Page(Words.Of("App"), Ui.Column([.. app]));
        if (firstRun)
        {
            if (googleWorks) SyncBoxes[SyncWay.Google] = Ui.Check(Words.Of("My &Google account"));
            SyncBoxes[SyncWay.Dropbox] = Ui.Check(Words.Of("My &Dropbox"));
            SyncBoxes[SyncWay.Wifi] = Ui.Check(Words.Of("The same &Wi-Fi, without an account"));
            string why = Words.Of("Do you use Daily Finds on more than one device? It can keep your finds, picks and music choices the same on all of them. Tick one way or more, or leave this empty.");
            var ways = Ui.Group(Words.Of("Sync my devices with"), [.. SyncBoxes.Values]);
            // Read when someone comes to the first box with Tab.
            ways.AccessibleDescription = why;
            Page(Words.Of("Sync"), Ui.Column(Ui.Label(why), ways,
                Ui.Label(Words.Of("After you choose Start, Daily Finds helps you connect. From then on it syncs by itself. If another device is connected already, your music choices come from there. You can change this later with Sync with other devices, in the File menu."))));
        }

        string intro = firstRun ? Words.Of("Choose what you want each day, or press Enter to start with everything. You can change this later in Settings.") : StartsNext;
        var note = new TextBox { Text = intro, ReadOnly = true, BorderStyle = BorderStyle.None, AccessibleName = firstRun ? Words.Of("Welcome") : Words.Of("Note"), TabStop = true };
        AccessibleDescription = intro;
        Controls.Add(Ui.Stack(Tabs, note, Tabs, Ui.Row(Ok, Cancel)));
        if (firstRun) { Ok.Text = Words.Of("Start"); Cancel.Text = Words.Of("Close"); }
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
        Kinds.Values.All(box => !box.Checked) ? (Words.Of("Choose at least one of song, artist or album."), 0, Kinds[PickKind.Song]) :
        !Genres.Chosen.Any() ? (Words.Of("Choose at least one genre."), 1, Genres.Search) :
        !Countries.Chosen.Any() ? (Words.Of("Choose at least one country."), 2, Countries.Search) :
        Eras.Values.All(box => !box.Checked) ? (Words.Of("Choose at least one era."), 3, Eras[0]) :
        PlatformBoxes.Values.All(box => !box.Checked) ? (Words.Of("Choose at least one platform."), 5, PlatformBoxes[Platforms.Names[0]]) : null;

    internal bool TryAccept()
    {
        if (Missing() != null) return false;
        bool all = Genres.All;
        Result = before with
        {
            Kinds = [.. Kinds.Where(pair => pair.Value.Checked).Select(pair => pair.Key)], OnThisDay = OnThisDay.Checked, AllGenres = all, GenreIds = all ? [] : [.. Genres.Chosen],
            Eras = [.. Eras.Where(pair => pair.Value.Checked).Select(pair => pair.Key)],
            Popularity = PopularityButtons.First(pair => pair.Value.Checked).Key, Lyrics = LyricsButtons.First(pair => pair.Value.Checked).Key, Ai = AiButtons.First(pair => pair.Value.Checked).Key, Free = FreeButtons.First(pair => pair.Value.Checked).Key, Closing = ClosingButtons.First(pair => pair.Value.Checked).Key,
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
