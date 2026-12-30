using System.Text;

namespace DailyFinds;

/// <summary>The first start.</summary>
internal sealed class SetupScreen(Services app) : Screen(app, "Welcome to " + AppInfo.Name)
{
    protected override IReadOnlyList<Part> Build() =>
    [
        new("", [new("what", "Each day you get a song, an artist and an album to discover, from any genre, any country and any era. You get what the day gives you, and you can save what you like."),
            new("how", "Start with everything now, or choose what you want first. You can change it later in Settings."), new("start", "Start", RowKind.Button, Start)]),
        new("Choose first, if you like", SettingsScreen.Rows(this)),
        new(SyncPage.SetupTitle, [new("sync", SyncPage.SetupWhy), .. SyncPage.SetupWays(App.Syncing.Google.Available).Select(row =>
            new Row(row.Way.ToString(), Plain(row.Text), RowKind.Switch, () => { if (!sync.Remove(row.Way)) sync.Add(row.Way); Refresh(); }, sync.Contains(row.Way)))], SyncPage.SetupAfterOnPhone)
    ];

    private readonly HashSet<SyncWay> sync = [];

    private void Start()
    {
        if (App.Choices.Problem is { } problem) { Tell("Almost there", problem); return; }
        if (!Save(App.Begin)) return;
        if (sync.Count > 0)
        {
            App.Connecting = true;
            _ = App.Syncing.Start();
        }
        App.Begun([.. sync]);
    }
}

/// <summary>The four tabs, and what goes on whichever one is open.</summary>
internal sealed class Tabs : UITabBarController
{
    private static readonly TimeSpan BetweenTries = TimeSpan.FromMinutes(10);
    private readonly Services app;
    private readonly TodayScreen today;
    private NSTimer? clock;
    private DateOnly announced;
    private long tried, nextCheck;
    private bool damageTold, appeared;
    private GitHubOffer? offered;
    private Version? told;

    internal Tabs(Services app)
    {
        this.app = app;
        today = new(app);
        // An iPad's own tabs at the top never finish laying out when the text size changes on a page like Genres, and the app stops.
        // So an iPad gets the same tabs at the bottom as an iPhone.
        if (OperatingSystem.IsIOSVersionAtLeast(17)) TraitOverrides.HorizontalSizeClass = UIUserInterfaceSizeClass.Compact;
        (Screen, string)[] pages = [(today, "music.note"), (new FindsScreen(app), "heart"), (new HistoryScreen(app), "clock"), (new SettingsScreen(app, this), "gearshape")];
        ViewControllers = [.. pages.Select(page => new UINavigationController(page.Item1) { TabBarItem = new(page.Item1.Title, UIImage.GetSystemImage(page.Item2), null) })];
        app.Keeper.Trouble += text => { if (Awake) Say(text); };
        app.Keeper.Done += () => { NewDay(); Current?.Refresh(); };
        app.Syncing.Received += _ =>
        {
            Current?.Reload();
            app.Keeper.Forget();
            Work();
        };
        app.Days.DayFilled += day => BeginInvokeOnMainThread(() => Filled(day));
    }

    /// <summary>What an update changed, told once.</summary>
    internal string? News { get; set; }
    /// <summary>What was ticked in setup, to be connected first.</summary>
    internal IReadOnlyList<SyncWay> Connect { get; init; } = [];
    internal Screen? Current => (SelectedViewController as UINavigationController)?.TopViewController as Screen;
    private bool Awake => clock != null;

    /// <summary>Also said when a box is open, because the line under it cannot be reached then.</summary>
    private void Say(string text) { if (Current is { } screen) screen.Say(text); else app.Speak(text); }

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (appeared) return;
        appeared = true;
        if (News is { } news) { News = null; Current?.Tell(WhatsNew.Title, news); }
        if (Connect.Count > 0) Current?.Show(new UINavigationController(new SyncScreen(app, Connect)));
        Came();
    }

    internal void GoToday()
    {
        SelectedIndex = 0;
        (SelectedViewController as UINavigationController)?.PopToRootViewController(false);
        today.ShowNew();
    }

    // ---- Coming and going ----

    /// <summary>The app is in front, or is there again.</summary>
    internal void Came()
    {
        // iOS can also start the app, and its pages, without anyone there.
        if (!appeared || Awake || UIApplication.SharedApplication.ApplicationState == UIApplicationState.Background) return;
        clock = NSTimer.CreateRepeatingScheduledTimer(30, _ => Tick());
        app.Keeper.Ask();
        app.Keeper.Clear();
        TimeZoneInfo.ClearCachedData();
        // Someone who comes back to the list gets the day it is now. Anywhere else they are told.
        if (Current == today && today.InFront) today.ShowNew(); else NewDay();
        app.Keeper.Forget();
        Work();
        Damage();
        _ = LookForUpdate(false);
    }

    /// <summary>Waits while something else is open.</summary>
    private void Damage()
    {
        if (damageTold || app.Library.DamagedFiles.Count == 0 || Current is not { InFront: true } screen) return;
        damageTold = true;
        screen.Tell("Some saved files could not be read", $"These could not be read: {string.Join(", ", app.Library.DamagedFiles)}. They were left as they are, and nothing new will be saved to them. First close the app fully and open it again, because this can pass. If it stays, you can start fresh by deleting the app and installing it again. That also removes your finds and history.");
    }

    internal void Went()
    {
        clock?.Invalidate();
        clock = null;
    }

    private void Work()
    {
        tried = Environment.TickCount64;
        _ = app.Keeper.Work();
    }

    private void Tick()
    {
        TimeZoneInfo.ClearCachedData();
        if (app.Days.Today > today.Date) { if (app.Library.Day(app.Days.Today) == null && !app.Keeper.Working) Work(); NewDay(); }
        Damage();
        Offer();
        if (Environment.TickCount64 - tried > BetweenTries.TotalMilliseconds) Work();
    }

    private void NewDay()
    {
        var now = app.Days.Today;
        if (!Awake || now <= today.Date) return;
        DayPicks? day = null;
        if (Services.Try(() => day = app.Days.Ready()) != null || day?.Date != now || day.Missing().Any() && app.Keeper.Working) return;
        today.Offered = true;
        if (announced == now) return;
        announced = now;
        Say(Current == today ? "New picks are ready. The button at the top shows them." : "New picks are ready on the Today tab.");
    }

    private void Filled(DayPicks day)
    {
        if (day.Date != today.Date) { NewDay(); return; }
        today.Refresh();
        if (day.Missing().Any()) { today.Waiting = true; return; }
        if (today.Waiting && Awake) Say("All of today's picks are here.");
        today.Waiting = false;
    }

    // ---- New versions ----

    internal async Task LookForUpdate(bool asked)
    {
        long now = Environment.TickCount64;
        if (!asked && (now < nextCheck || !app.Library.Choices.CheckUpdates)) return;
        // Once a day, or sooner when GitHub could not be reached.
        nextCheck = now + (long)TimeSpan.FromDays(1).TotalMilliseconds;
        if (asked) Say("Checking for updates.");
        GitHubOffer? offer;
        try { offer = await app.CheckUpdate(); }
        catch (SourceException)
        {
            nextCheck = now + (long)BetweenTries.TotalMilliseconds;
            if (asked) Say("GitHub could not be reached. Try again in a moment.");
            return;
        }
        if (offer == null) { if (asked) Say($"You have the newest version, {app.Version}."); return; }
        if (!asked && offer.Version == told) return;
        offered = offer;
        Offer();
    }

    /// <summary>Tells about a new version, but never on top of something else that is open.</summary>
    private void Offer()
    {
        if (offered is not { } offer || !Awake || Current is not { InFront: true } screen) return;
        offered = null;
        told = offer.Version;
        screen.Box($"Version {offer.Version} is available", WhatsNew.Plain(offer.Notes) + "\n\nInstall it the same way as this version. Your finds and settings stay.",
            "Download", async () => { if (!await screen.Browse(offer.Download)) screen.Say("That link could not be opened."); }, "Later");
    }
}

internal sealed class TodayScreen : Screen
{
    private DayPicks? day;
    private bool offered;

    internal TodayScreen(Services app) : base(app, "Today") => Take();

    /// <summary>The day that is showing. It stays, so a list never changes under someone who is reading it.</summary>
    internal DateOnly Date { get; private set; }
    /// <summary>Something was still missing when this day was shown.</summary>
    internal bool Waiting { get; set; }
    /// <summary>A newer day is ready.</summary>
    internal bool Offered { set { if (offered == value) return; offered = value; Refresh(); } }

    private string? Take()
    {
        string? trouble = Services.Try(() => day = App.Days.Ready());
        Date = day?.Date ?? App.Days.Today;
        Waiting = day?.Missing().Any() != false;
        offered = false;
        return trouble;
    }

    internal void ShowNew()
    {
        var before = Date;
        // What was said about them is old news now.
        if (offered) Write("");
        if (Take() is { } trouble) Say(trouble);
        Refresh();
        if (Date != before) Learn();
    }

    protected override void Came() => Learn();
    private void Learn() { if (App.Library.Day(Date) is { } now) _ = App.Learn([.. now.Picks, .. now.OnThisDay is { } old ? [old] : Array.Empty<Pick>()]); }

    protected override IReadOnlyList<Part> Build()
    {
        Part list = new(Date.ToString("D"), [.. App.Lists.Today(App.Library.Day(Date) ?? day, Date).Select(entry => PickMenu.Line(this, entry, Place.Today))]);
        Part top = new("", offered ? [new("new", "Show the new picks", RowKind.Button, () =>
        {
            ShowNew();
            // This button goes away, so VoiceOver is taken to the top of the new list.
            Focus(1, 0);
        })] : []);
        return [top, list];
    }
}

/// <summary>A page with a search box at the top.</summary>
internal abstract class SearchScreen : Screen
{
    private readonly UISearchController box = new(searchResultsController: null) { ObscuresBackgroundDuringPresentation = false, HidesNavigationBarDuringPresentation = false };

    protected SearchScreen(Services app, string title, string? hint) : base(app, title)
    {
        if (hint == null) return;
        box.SearchBar.Placeholder = hint;
        box.SearchBar.SearchTextField.AccessibilityLabel = hint;
        box.SearchBar.TextChanged += (_, e) => Look(e.SearchText);
        box.SearchBar.CancelButtonClicked += (_, _) => Look("");
        NavigationItem.SearchController = box;
        NavigationItem.HidesSearchBarWhenScrolling = false;
        // An iPad would make it a small button in the corner.
        if (OperatingSystem.IsIOSVersionAtLeast(16)) NavigationItem.PreferredSearchBarPlacement = UINavigationItemSearchBarPlacement.Stacked;
        DefinesPresentationContext = true;
    }

    internal string Words { get; private set; } = "";
    internal void Look(string words) { Words = words; Refresh(); }
}

internal sealed class FindsScreen(Services app) : SearchScreen(app, "Finds", "Search your finds")
{
    private static readonly string[] Kinds = ["Everything", "Songs", "Artists", "Albums"];
    private int kind;

    protected override IReadOnlyList<Part> Build()
    {
        var rows = App.Lists.Finds(Words, kind == 0 ? null : (PickKind)(kind - 1), "Nothing is saved yet. Open a pick and choose Save to Finds.");
        int found = rows.Count(row => row.Pick != null);
        return
        [
            new("", [new("show", "Show: " + Kinds[kind], RowKind.Button, () => Choose("Show", [.. Kinds.Select((name, at) => (name, (Action)(() => { kind = at; Refresh(); })))])),
                new("friend", "Add from a friend", RowKind.Button, () => AddFromFriend(App.Copied())), new("export", "Export", RowKind.Button, Export)]),
            new(found == 1 ? "1 find" : $"{found} finds", [.. rows.Select(entry => PickMenu.Line(this, entry, Place.Finds))])
        ];
    }

    internal void AddFromFriend(string? text)
    {
        const string title = "Add a find from a friend";
        if (FindMessage.Read(text ?? "", App.Genres, App.Countries) is not { } got)
        {
            Tell(title, "No find was found. Copy your friend's whole message, down to its last line, and then choose this again. If the phone asks whether the app may paste, allow it.");
            return;
        }
        string name = Picker.NameOf(got.Pick.Kind, got.Pick.Title, got.Pick.ArtistName), from = got.From == "" ? "a friend" : got.From;
        if (App.Library.HasFind(got.Pick)) { Tell(title, $"{name} is already in your finds."); return; }
        Box("Add this to your finds?", $"{ShareText.Line(got.Pick)}\nFrom {from}{(got.Note == "" ? "" : ", who says: " + got.Note)}", "Add", () =>
        {
            if (!Save(() => App.Library.SaveFinds(App.Library.Finds.Append(new(got.Pick, App.Days.Today, got.Note, from))))) return;
            Refresh();
            Say($"Added to Finds: {name}, from {from}.");
        }, "Cancel");
    }

    private void Export()
    {
        if (App.Library.Finds.Count == 0) { Say("There are no finds to export yet."); return; }
        void Out(string name, string text)
        {
            // iOS clears this folder, and the next export takes its place. Someone can still try a second way to save it.
            string path = Path.Combine(Path.GetTempPath(), name);
            if (!Save(() => File.WriteAllText(path, text, new UTF8Encoding(true)))) return;
            PickMenu.Out(this, NSUrl.FromFilename(path), done => { if (done) Say("Exported."); });
        }
        Choose("Export finds", [("As text", () => Out("My finds.txt", FindsExport.Text(App.Library.Finds))), ("As a spreadsheet, CSV", () => Out("My finds.csv", FindsExport.Csv(App.Library.Finds)))]);
    }
}

internal sealed class HistoryScreen(Services app) : Screen(app, "History")
{
    protected override IReadOnlyList<Part> Build()
    {
        Row journey = new("journey", "Your music journey", RowKind.Opens, () => Push(new TextScreen(App, "Your music journey", Journey.Text(App.Library, App.Genres, App.Days.Today))));
        // The newest day is on the Today tab, unless a newer one has come since.
        var shown = (TabBarController as Tabs)?.ViewControllers is [UINavigationController { ViewControllers: [TodayScreen today, ..] }, ..] ? today.Date : App.Days.Today;
        return
        [
            new("", App.Lists.StreakText(App.Days.Today) is { Length: > 0 } streak ? [new("streak", streak), journey] : [journey]),
            new("Earlier days", [.. App.Lists.History(App.Days.Today, shown).Select(entry => PickMenu.Line(this, entry, Place.History))])
        ];
    }
}
