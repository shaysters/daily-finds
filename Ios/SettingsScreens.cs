using System.Collections.Immutable;
using System.Globalization;
using UserNotifications;

namespace DailyFinds;

internal sealed class SettingsScreen(Services app, Tabs tabs) : Screen(app, "Settings")
{
    private static readonly string[] Pages = ["Picks", "Genres", "Countries", "Eras", "Music", "Platforms", "App"];

    /// <summary>The pages of the settings, each with what is chosen there.</summary>
    internal static IReadOnlyList<Row> Rows(Screen from) => [.. Pages.Select(page => new Row(page, $"{page}: {Now(from.App, page)}", RowKind.Opens, () => from.Push(page switch
    {
        "Genres" => TickScreen.For(from.App, true),
        "Countries" => new CountriesScreen(from.App),
        _ => new ChoicesScreen(from.App, page)
    })))];

    /// <summary>What is chosen on a page, in a few words.</summary>
    internal static string Now(Services app, string page)
    {
        var now = app.Choices;
        string Some<T>(IReadOnlyCollection<T> chosen, int all, Func<T, string> name) => chosen.Count == all ? "all" : chosen.Count > 3 ? $"{chosen.Count} of {all}" : string.Join(", ", chosen.Select(name));
        return page switch
        {
            "Picks" => string.Join(", ", now.Kinds.Order().Select(kind => kind.ToString().ToLowerInvariant())) + (now.OnThisDay ? ", on this day" : "") + ", at " + (now.NewDayAt == TimeOnly.MinValue ? "midnight" : now.NewDayAt.ToString("t")),
            "Genres" => now.AllGenres ? "all" : $"{now.GenreIds.Count} of {app.Genres.All.Count}",
            "Countries" => now.AllCountries ? "all" : $"{now.CountryCodes.Count} of {app.Countries.All.Count}",
            "Eras" => Some([.. now.Eras.Order()], Choices.EveryEra.Count, SettingsText.Era),
            "Music" => Plain(SettingsText.Popularities.First(row => row.Value == now.Popularity).Text).Split(':')[0].ToLowerInvariant() + ", " + Plain(SettingsText.Lyrics.First(row => row.Value == now.Lyrics).Text).ToLowerInvariant(),
            "Platforms" => Some(now.Platforms, Platforms.Names.Count, name => name),
            _ => !now.Notify ? "notification off" : app.Keeper.Allowed ? "notification on" : "notification on, but held back by the phone's settings"
        };
    }

    protected override IReadOnlyList<Part> Build() =>
    [
        new("What you get", Rows(this), SettingsText.StartsNext),
        new("", [new("never", App.Library.Blocks.Count == 0 ? "Never again list: empty" : $"Never again list: {App.Library.Blocks.Count}", RowKind.Opens, () => Push(new BlockedScreen(App))),
            new("sync", SyncPage.Summary(App.Syncing), RowKind.Opens, () => Push(new SyncScreen(App)))]),
        new("About the app",
        [
            new("help", "How it works", RowKind.Opens, () => Push(new TextScreen(App, "How it works", Help))),
            new("update", "Check for updates", RowKind.Button, () => _ = tabs.LookForUpdate(true)),
            new("news", WhatsNew.Title, RowKind.Opens, () => Push(new TextScreen(App, WhatsNew.Title, WhatsNew.Now(Services.System, App.Version)))),
            new("about", "About " + AppInfo.Name, RowKind.Opens, () => Push(new TextScreen(App, "About", AppInfo.AboutVersion(App.Version.ToString())))),
            new("tip", AppInfo.TipText, RowKind.Button, async () => { if (await Browse(AppInfo.Donate)) Write(AppInfo.DonateOpened); else Say("That link could not be opened."); })
        ])
    ];

    private const string Help = """
        Each day:
        The Today tab has your picks. They come at midnight, or at the time you choose in Settings, and stay as they are.
        Double tap a pick to open it. Its page tells why it was picked and has a button for everything you can do.
        With VoiceOver:
        You do not have to open a pick to use it. While you are on it, flick up or down with one finger until you hear what you want, and double tap. Play preview is the first one when you flick down.
        Double tap with two fingers to stop a preview. On a pick's page, that also starts it.
        Messages, such as "Saved to Finds", are said by themselves. They are also written above the tabs.
        While a preview plays, the Stop preview button is just above the tabs.
        Finds:
        Save to Finds keeps a pick with a note, if you want one.
        Send to a friend makes a message for any app. If your friend has the app, on a phone or a computer, they can add it to their finds.
        When you get such a message, copy it, and choose Add from a friend on the Finds tab.
        While the app is closed:
        A notification can tell you about new picks. Turn it on in Settings, under App. Open the app now and then: it gets the next day's music while it is open, and the notifications stop a week after you last opened it.
        More than one device:
        Sync with other devices, in Settings, keeps your finds, picks and choices the same on all of them.
        Without syncing, your finds, history and settings stay on this device, and are in its backup. Deleting the app removes them.
        """;
}

/// <summary>A page that changes choices. They are saved when it is left.</summary>
internal abstract class ChangeScreen(Services app, string title, string? hint = null) : SearchScreen(app, title, hint)
{
    private bool waiting, counted;
    private UINavigationController? way;

    // Told for every page that goes, also for those under the one on top.
    public override void DidMoveToParentViewController(UIViewController? parent)
    {
        base.DidMoveToParentViewController(parent);
        if (parent != null == counted) return;
        counted = parent != null;
        App.Editing += counted ? 1 : -1;
        if (counted) App.Syncing.Received += Outdated; else App.Syncing.Received -= Outdated;
    }

    // Only comes while the app is not on the screen. What this page still has must not be saved over it later.
    private void Outdated(bool today)
    {
        // Choices that cannot be saved yet are still being made.
        if (Problem == null) Renew();
        Refresh();
    }

    /// <summary>Takes the choices as they are saved now.</summary>
    protected abstract void Renew();

    /// <summary>What cannot be saved now, or null.</summary>
    protected abstract string? Problem { get; }
    protected abstract bool Changed { get; }
    protected abstract void Store();
    /// <summary>False while a page is still open where the choice can be put right.</summary>
    protected virtual bool Last(UINavigationController way) => !(way.ViewControllers ?? []).Contains(this);

    private void Keep() { if (Changed && Problem == null) Save(Store); }

    protected override void Came()
    {
        if (!waiting) App.Left += Keep;
        waiting = true;
        way = NavigationController;
    }

    public override void ViewWillDisappear(bool animated)
    {
        base.ViewWillDisappear(animated);
        if (waiting) App.Left -= Keep;
        waiting = false;
        Keep();
    }

    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        // This page is gone, so the one under it tells.
        if (way is { } place && Last(place) && Changed && Problem is { } problem) (place.TopViewController as Screen)?.Tell("This was not changed", problem + " Your last choice stays.");
    }
}

internal class ChoicesScreen(Services app, string page) : ChangeScreen(app, page)
{
    private readonly string page = page;
    private Choices choices = app.Choices;
    // Nine in the morning is only a first suggestion.
    private TimeOnly time = app.Choices.NewDayAt == TimeOnly.MinValue ? new(9, 0) : app.Choices.NewDayAt;

    // Only what this page has, so nothing chosen elsewhere is undone.
    private Choices Next
    {
        get
        {
            var now = App.Choices;
            return page switch
            {
                "Picks" => now with { Kinds = choices.Kinds, OnThisDay = choices.OnThisDay, NewDayAt = choices.NewDayAt, SurpriseOn = choices.SurpriseOn },
                "Countries" => now with { LocalArtists = choices.LocalArtists, NativeLanguage = choices.NativeLanguage },
                "Eras" => now with { Eras = choices.Eras },
                "Music" => now with { Popularity = choices.Popularity, Lyrics = choices.Lyrics, Ai = choices.Ai, Free = choices.Free },
                "Platforms" => now with { Platforms = choices.Platforms, DefaultPlatform = choices.DefaultPlatform },
                _ => now with { Notify = choices.Notify, CheckUpdates = choices.CheckUpdates, ShowStreak = choices.ShowStreak, Appearance = choices.Appearance }
            };
        }
    }

    protected override void Renew()
    {
        choices = App.Choices;
        if (choices.NewDayAt != TimeOnly.MinValue) time = choices.NewDayAt;
    }

    protected override string? Problem => Next.Problem;
    protected override bool Changed => Next != App.Choices;
    protected override void Store() => App.Change(Next);

    protected void Set(Choices next) { choices = next; Refresh(); }
    protected Choices Chosen => choices;

    protected Row Flip(string key, string text, bool on, Func<bool, Choices> next) => new(key, Plain(text), RowKind.Switch, () => Set(next(!on)), on);
    private Part Radios<T>(string title, IEnumerable<(T Value, string Text)> options, T now, Func<T, Choices> next, string foot = "") =>
        new(title, [.. options.Select(option => new Row($"{option.Value}", Plain(option.Text), RowKind.Choice, () => Set(next(option.Value)), EqualityComparer<T>.Default.Equals(option.Value, now)))], foot);

    protected override IReadOnlyList<Part> Build() => page switch
    {
        "Picks" => Picks(),
        "Eras" => [new("Music from", [.. Choices.EveryEra.Select(era => Flip($"{era}", SettingsText.Era(era), choices.Eras.Contains(era), on => choices with { Eras = on ? choices.Eras.Add(era) : choices.Eras.Remove(era) }))])],
        "Music" =>
        [
            Radios("How well known", SettingsText.Popularities, choices.Popularity, value => choices with { Popularity = value }),
            Radios("Lyrics", SettingsText.Lyrics, choices.Lyrics, value => choices with { Lyrics = value }, SettingsText.LyricsNote),
            Radios("AI artists", SettingsText.Ai, choices.Ai, value => choices with { Ai = value }, SettingsText.AiNote),
            Radios(SettingsText.FreeTitle, SettingsText.Free, choices.Free, value => choices with { Free = value }, SettingsText.FreeNote)
        ],
        "Platforms" =>
        [
            new("", [new("main", "Open picks in: " + choices.DefaultPlatform, RowKind.Button, () => Choose("Open picks in", [.. choices.Platforms.Select(platform => (platform, (Action)(() => Set(choices with { DefaultPlatform = platform }))))]))],
                "Links open in the platform's own app if you have it, and in your browser if not."),
            new("Platforms I use", [.. Platforms.Names.Select(platform => Flip(platform, platform, choices.Platforms.Contains(platform), on =>
            {
                string[] next = [.. Platforms.Names.Where(name => name == platform ? on : choices.Platforms.Contains(name))];
                return choices with { Platforms = next, DefaultPlatform = next.Contains(choices.DefaultPlatform) ? choices.DefaultPlatform : next.FirstOrDefault() ?? choices.DefaultPlatform };
            }))])
        ],
        _ => AppPage()
    };

    private IReadOnlyList<Part> Picks()
    {
        bool midnight = choices.NewDayAt == TimeOnly.MinValue;
        var when = Radios("When should new picks come?", [(true, "At midnight, your time"), (false, "At a time I choose")], midnight, value => choices with { NewDayAt = value ? TimeOnly.MinValue : time });
        if (!midnight) when = when with { Rows = [.. when.Rows, new("time", "Time: " + time.ToString("t"), RowKind.Button, () => Show(new UINavigationController(new TimeScreen("Time", time, set => { if (set != TimeOnly.MinValue) time = set; Set(choices with { NewDayAt = set }); }))))] };
        return
        [
            new("Each day, give me", [.. Enum.GetValues<PickKind>().Select(kind => Flip($"{kind}", kind switch { PickKind.Song => "A song", PickKind.Artist => "An artist", _ => "An album" }, choices.Kinds.Contains(kind),
                on => choices with { Kinds = [.. on ? choices.Kinds.Append(kind).Distinct().Order() : choices.Kinds.Where(row => row != kind)] })),
                Flip("old", SettingsText.OnThisDay, choices.OnThisDay, on => choices with { OnThisDay = on })]),
            when,
            new("Surprise days", [.. Enumerable.Range(1, 7).Select(number => (DayOfWeek)(number % 7)).Select(day => Flip($"{day}", CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day), choices.SurpriseOn.Contains(day),
                on => choices with { SurpriseOn = on ? choices.SurpriseOn.Add(day) : choices.SurpriseOn.Remove(day) }))], SettingsText.SurpriseNote)
        ];
    }

    // ---- The app itself ----

    private IReadOnlyList<Part> AppPage()
    {
        var notify = new Row("notify", "Show a notification when the day's new picks come", RowKind.Switch, () => _ = Notify(!choices.Notify), choices.Notify);
        Row[] held = choices.Notify && !App.Keeper.Allowed ? [new("held", "The phone's own settings hold this app's notifications back at the moment."), new("open", "Open the phone's settings for this app", RowKind.Button, () => _ = Browse(new Uri(UIApplication.OpenSettingsUrlString)))] : [];
        return
        [
            new("Notification", [notify, .. held], "It comes without sound if your new picks come between midnight and 6 in the morning."),
            new("", [Flip("updates", "Check for updates by itself", choices.CheckUpdates, on => choices with { CheckUpdates = on }), Flip("streak", "Show my listening streak in History", choices.ShowStreak, on => choices with { ShowStreak = on })]),
            Radios("Appearance", [(AppearanceMode.System, "Same as the phone"), (AppearanceMode.Light, "Light"), (AppearanceMode.Dark, "Dark")], choices.Appearance, value => { App.Lookout(value); return choices with { Appearance = value }; })
        ];
    }

    private async Task Notify(bool on)
    {
        Set(choices with { Notify = on });
        if (!on) return;
        var (allowed, _) = await UNUserNotificationCenter.Current.RequestAuthorizationAsync(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
        App.Keeper.Ask();
        if (allowed) return;
        Set(choices with { Notify = false });
        Tell("Notifications are not allowed", $"The phone does not let {AppInfo.Name} show notifications. You can allow them in the phone's Settings, under Apps, and then turn this on again.");
    }

    protected override void Came() { base.Came(); App.Keeper.Asked += Refresh; App.Keeper.Ask(); }
    public override void ViewWillDisappear(bool animated) { App.Keeper.Asked -= Refresh; base.ViewWillDisappear(animated); }
}

internal sealed class CountriesScreen(Services app) : ChoicesScreen(app, "Countries")
{
    protected override IReadOnlyList<Part> Build() =>
    [
        new("",
        [
            new("places", "Choose countries and regions: " + SettingsScreen.Now(App, "Countries"), RowKind.Opens, () => Push(TickScreen.For(App, false))),
            Flip("local", SettingsText.Local, Chosen.LocalArtists, on => Chosen with { LocalArtists = on }),
            Flip("native", SettingsText.Native, Chosen.NativeLanguage, on => Chosen with { NativeLanguage = on })
        ], SettingsText.CountryNote)
    ];
}

/// <summary>Genres or countries to tick: the families, what is in one, or what a search finds.</summary>
internal sealed class TickScreen : ChangeScreen
{
    /// <summary>One set of ticks for the page and the families opened from it.</summary>
    private sealed class Ticks(TickModel model) { internal TickModel Model { get; set; } = model; internal bool Changed; }

    private readonly Ticks ticks;
    private readonly bool genres;
    private readonly string? group;

    private TickScreen(Services app, bool genres, string? group, Ticks ticks) : base(app, group ?? (genres ? "Genres" : "Countries"), group != null ? null : genres ? "Find a genre" : "Find a country or region") =>
        (this.genres, this.group, this.ticks) = (genres, group, ticks);

    internal static TickScreen For(Services app, bool genres)
    {
        return new(app, genres, null, new(Saved(app, genres)));
    }

    private static TickModel Saved(Services app, bool genres) =>
        genres ? TickModel.Of(app.Genres, app.Choices.AllGenres, app.Choices.GenreIds) : TickModel.Of(app.Countries, app.Choices.AllCountries, app.Choices.CountryCodes);

    // A family has the ticks of the page it was opened from, which is told first.
    protected override void Renew() { if (group == null) (ticks.Model, ticks.Changed) = (Saved(App, genres), false); }

    private TickModel Model => ticks.Model;
    private string One(int number) => genres ? number == 1 ? "genre" : "genres" : number == 1 ? "place" : "places";

    protected override string? Problem => Model.Chosen.Any() ? null : $"Tick at least one {(genres ? "genre" : "country or region")}.";
    protected override bool Changed => ticks.Changed;
    protected override bool Last(UINavigationController way) => !(way.ViewControllers ?? []).OfType<TickScreen>().Any(screen => screen.ticks == ticks);
    protected override void Store()
    {
        var chosen = Model.All ? [] : Model.Chosen.ToImmutableHashSet();
        App.Change(genres ? App.Choices with { AllGenres = Model.All, GenreIds = chosen } : App.Choices with { AllCountries = Model.All, CountryCodes = chosen });
        ticks.Changed = false;
    }

    protected override IReadOnlyList<Part> Build()
    {
        Part all = new("", [new("all", "Tick all", RowKind.Button, () => Every(true)), new("none", "Tick none", RowKind.Button, () => Every(false))]);
        if (group == null && string.IsNullOrWhiteSpace(Words))
            return [all, new(Model.TotalText, [.. Model.Groups.Select(family => new Row(family, Model.GroupText(family), RowKind.Opens, () => Push(new TickScreen(App, genres, family, ticks))))])];
        var found = group != null ? Model.In(group) : Model.Search(Words);
        return [all, new(group != null ? Model.GroupText(group) : found.Count == 0 ? "Nothing found" : $"{found.Count} found",
            [.. found.Select(row => new Row(row.Item.Id, row.Under == null ? row.Item.Name : $"{row.Item.Name}, under {row.Under}", RowKind.Tick, () => Tick(row), Model.Ticked(row.Item.Id), group == null ? 0 : row.Depth))])];
    }

    private void Every(bool on)
    {
        if (group == null) Model.SetAll(on); else Model.SetGroup(group, on);
        ticks.Changed = true;
        Refresh();
        Say(on ? "All ticked." : "None ticked.");
    }

    private void Tick(TickRow row)
    {
        bool on = !Model.Ticked(row.Item.Id);
        int before = Model.Chosen.Count();
        Model.Set(row.Item.Id, on);
        ticks.Changed = true;
        Refresh();
        int more = Math.Abs(Model.Chosen.Count() - before) - 1;
        if (more > 0) Say($"{(on ? "Ticked" : "Unticked")}, with {more} {One(more)} under it.");
        else Write("");
    }
}

/// <summary>Everything from "Never again", to change or undo.</summary>
internal sealed class BlockedScreen(Services app) : Screen(app, "Never again list")
{
    protected override IReadOnlyList<Part> Build()
    {
        var blocks = App.Library.Blocks;
        return [new("", [new("top", blocks.Count == 0 ? "Nothing is here." : "Double tap one to change or remove it."), .. blocks.Select(block => new Row($"{block.Target} {block.Id}", block.Text, RowKind.Button, () => Ask(block)))])];
    }

    private void Ask(Block block)
    {
        void Remove() => Change(block, null);
        if (block.Target is BlockTarget.Artist or BlockTarget.Genre) PickMenu.Wider(this, block, next => Change(block, next), Remove);
        else Box("Never again", block.Text, "Remove from this list", Remove, "Cancel");
    }

    /// <param name="next">Null removes it.</param>
    private void Change(Block block, Block? next)
    {
        int at = App.Library.Blocks.ToList().IndexOf(block);
        if (!Save(() => App.Library.SaveBlocks(App.Library.Blocks.Select(row => row == block ? next : row).OfType<Block>()))) return;
        App.Keeper.Forget();
        Refresh();
        if (next != null) { Say("Saved."); return; }
        // Its line is gone, so VoiceOver goes to the one that took its place.
        Focus(0, App.Library.Blocks.Count == 0 ? 0 : Math.Min(at, App.Library.Blocks.Count - 1) + 1);
        Say("Removed.");
    }
}
