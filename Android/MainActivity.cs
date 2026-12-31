using System.Text;
using Android.Content.PM;
using Android.Text;

namespace DailyFinds;

[Activity(MainLauncher = true, Exported = true, ConfigurationChanges = Kept, WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class MainActivity : Screen
{
    internal const string ShowToday = "io.github.shaysters.dailyfinds.TODAY", FromFriend = "io.github.shaysters.dailyfinds.FRIEND";
    /// <summary>Brings this screen to the front, without making a second one.</summary>
    internal const ActivityFlags Front = ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop;
    private const int ExportText = 1, ExportSheet = 2;
    private static readonly string[] Tabs = ["Today", "Finds", "History", "Settings"];
    private static readonly TimeSpan BetweenTries = TimeSpan.FromMinutes(10);

    private readonly Handler clock = new(Looper.MainLooper!);
    private readonly List<Button> tabs = [];
    private readonly List<PickRow> today = [];
    private LinearLayout? todayRows;
    private Button? fresh;
    // Kept when Android makes this screen again.
    private static readonly HashSet<SyncWay> sync = [];
    private PickAdapter? list;
    private TextView? count;
    private string search = "";
    private int kind, tab = -1;
    private DateOnly shownDate;
    private readonly List<(Button Button, Func<string> Text)> settings = [];
    private bool wasMissing, ticking;
    private long tried;
    // What was already told stays told when this screen is made again, as when the phone turns dark.
    private static DateOnly announced;
    private static bool damageTold;
    private static long nextCheck;
    private static GitHubOffer? offered;
    private static Version? told;
    private (int Code, Android.Net.Uri Place)? exporting;
    // A message that came while the saved files were still being read.
    private bool arrived;
    /// <summary>What a page that just closed itself had to say.</summary>
    internal static string? Leaving;

    internal static Intent Opening(Context from, string action) => new Intent(from, typeof(MainActivity)).SetAction(action)!.AddFlags(Front);

    protected override void Build()
    {
        // Some home screens and installers start a second one on top of the first.
        if (!IsTaskRoot && Intent?.Action == Intent.ActionMain && Intent.HasCategory(Intent.CategoryLauncher)) { Finish(); return; }
        App.Keeper.Trouble += Trouble;
        App.Keeper.Done += Done;
        App.Days.DayFilled += Filled;
        App.Syncing.Received += Synced;
        string? news = null;
        Services.Try(() => news = WhatsNew.Take(App.Library, "Android", App.Version));
        if (App.Library.HasChoices) Open(); else Setup();
        if (news != null) Tell(WhatsNew.Title, news);
        // The app was ended while devices were being connected in setup.
        if (App.Connecting) SyncActivity.Open(this);
        if (Saved is { } was && App.Library.HasChoices)
        {
            (search, kind) = (was.GetString("search") ?? "", was.GetInt("kind"));
            Go(was.GetInt("tab"));
        }
        if (exporting is { } export) Write(export.Code, export.Place);
        if (arrived || !Again && Intent?.Flags.HasFlag(ActivityFlags.LaunchedFromHistory) != true) Received(Intent);
    }

    protected override void OnSaveInstanceState(Bundle state)
    {
        base.OnSaveInstanceState(state);
        state.PutInt("tab", Math.Max(tab, 0));
        state.PutInt("kind", kind);
        state.PutString("search", search);
    }

    protected override void OnDestroy()
    {
        if (Shown) { App.Keeper.Trouble -= Trouble; App.Keeper.Done -= Done; App.Days.DayFilled -= Filled; App.Syncing.Received -= Synced; }
        base.OnDestroy();
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        if (Shown) Received(intent); else arrived = true;
    }

    private void Received(Intent? intent)
    {
        if (intent?.Action == ShowToday && App.Library.HasChoices) Go(0);
        if (intent?.Action == FromFriend) AddFromFriend(intent.GetStringExtra("text") ?? "");
    }

    // ---- The first start ----

    private void Setup()
    {
        Title = "Welcome to " + AppInfo.Name;
        Body.RemoveAllViews();
        settings.Clear();
        var column = Scroll(Body);
        column.AddView(Text("Each day you get a song, an artist and an album to discover, from any genre, any country and any era. You get what the day gives you, and you can save what you like."));
        column.AddView(Text("Start with everything now, or choose what you want first. You can change it later in Settings."));
        column.AddView(Button("Start", () =>
        {
            if (App.Choices.Problem is { } problem) { Tell("Almost there", problem); return; }
            if (!Save(App.Begin)) return;
            Open();
            if (sync.Count > 0)
            {
                App.Connect(sync);
                SyncActivity.Open(this);
                sync.Clear();
            }
            Came();
        }));
        column.AddView(Heading("Choose first, if you like"));
        foreach (string page in SettingsActivity.Pages) column.AddView(SettingsRow(page));
        column.AddView(Heading(SyncPage.SetupTitle));
        column.AddView(Text(SyncPage.SetupWhy));
        foreach (var (way, text) in SyncPage.SetupWays(App.Syncing.Google.Available, App.Syncing.Code.Available)) column.AddView(Check(Plain(text), sync.Contains(way), on => { if (on) sync.Add(way); else sync.Remove(way); }));
        column.AddView(Text(SyncPage.SetupAfterOnPhone));
    }

    private void Open()
    {
        if (tabs.Count == 0)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            for (int at = 0; at < Tabs.Length; at++)
            {
                int number = at;
                var button = Button(Tabs[at], () => Go(number));
                button.SetSingleLine(true);
                button.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
                button.SetPadding(0, 0, 0, 0);
                button.SetAccessibilityDelegate(new TabRole());
                tabs.Add(button);
                row.AddView(button, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
            }
            Foot.AddView(row);
        }
        Go(0);
    }

    private sealed class TabRole : View.AccessibilityDelegate
    {
        public override void OnInitializeAccessibilityNodeInfo(View host, Android.Views.Accessibility.AccessibilityNodeInfo info)
        {
            base.OnInitializeAccessibilityNodeInfo(host, info);
            info.Extras?.PutCharSequence("AccessibilityNodeInfo.roleDescription", "tab");
        }
    }

    private void Go(int to)
    {
        for (int at = 0; at < tabs.Count; at++) { tabs[at].Selected = at == to; tabs[at].SetTypeface(null, at == to ? Android.Graphics.TypefaceStyle.Bold : Android.Graphics.TypefaceStyle.Normal); }
        // A message about another tab is old news here.
        if (tab >= 0 && tab != to) Write("");
        tab = to;
        Title = Tabs[to];
        Body.RemoveAllViews();
        today.Clear();
        settings.Clear();
        (todayRows, fresh, list, count) = (null, null, null, null);
        switch (to)
        {
            case 0: BuildToday(); break;
            case 1: BuildFinds(); break;
            case 2: BuildHistory(); break;
            default: BuildSettings(); break;
        }
        // TalkBack says the name of the page that came in.
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) Body.AccessibilityPaneTitle = Tabs[to];
    }

    // ---- Coming and going ----

    protected override void Came()
    {
        Rows();
        if (Leaving is { } word) { Leaving = null; clock.PostDelayed(() => Say(word), 700); }
        if (tab < 0) return;
        App.Keeper.ClearNotice();
        App.Keeper.Plan();
        if (tab == 0) FillToday(anyDay: true); else Refresh();
        App.Keeper.Forget();
        Work();
        if (!ticking) { ticking = true; clock.PostDelayed(Tick, 30_000); }
        if (!damageTold && App.Library.DamagedFiles.Count > 0)
        {
            damageTold = true;
            Tell("Some saved files could not be read", $"These could not be read: {string.Join(", ", App.Library.DamagedFiles)}. They were left as they are, and nothing new will be saved to them. To start fresh, clear this app's storage in Android's settings. That also removes your finds and history.");
        }
        _ = LookForUpdate(false);
    }

    /// <summary>What was changed on another page is only written on its button, so TalkBack stays where it was.</summary>
    private void Rows() { foreach (var (button, text) in settings) if (text() is var now && button.Text != now) button.Text = now; }

    /// <summary>Another device sent something new.</summary>
    private void Synced(bool today)
    {
        if (IsDestroyed || tab < 0) return;
        Rows();
        Refresh();
        App.Keeper.Forget();
        Work();
    }

    protected override void OnPause()
    {
        ticking = false;
        clock.RemoveCallbacksAndMessages(null);
        base.OnPause();
    }

    private void Work()
    {
        tried = System.Environment.TickCount64;
        _ = App.Keeper.Work();
    }

    private void Tick()
    {
        if (!ticking) return;
        clock.PostDelayed(Tick, 30_000);
        TimeZoneInfo.ClearCachedData();
        if (App.Days.Today > shownDate) { if (App.Library.Day(App.Days.Today) == null && !App.Keeper.Working) Work(); NewDay(); }
        Offer();
        if (System.Environment.TickCount64 - tried > BetweenTries.TotalMilliseconds) Work();
    }

    private void NewDay()
    {
        var now = App.Days.Today;
        if (tab < 0 || now <= shownDate || !ticking) return;
        DayPicks? day = null;
        if (Services.Try(() => day = App.Days.Ready()) != null || day?.Date != now || day.Missing().Any() && App.Keeper.Working) return;
        if (fresh != null) fresh.Visibility = ViewStates.Visible;
        if (announced == now) return;
        announced = now;
        Say(tab == 0 ? "New picks are ready. The button at the top shows them." : "New picks are ready on the Today tab.");
    }

    private void Trouble(string text) { if (ticking) Say(text); }

    private void Done() { if (tab >= 0) { NewDay(); Refresh(); } }

    private void Filled(DayPicks day) => RunOnUiThread(() =>
    {
        if (IsDestroyed || tab < 0) return;
        if (day.Date == shownDate)
        {
            FillToday(anyDay: false);
            if (wasMissing && !day.Missing().Any()) { wasMissing = false; if (ticking) Say("All of today's picks are here."); }
        }
        else NewDay();
    });

    protected override void Refresh()
    {
        if (tab == 0) FillToday(anyDay: false);
        else if (tab == 1) FillFinds();
        else if (tab == 2) list?.Set(App.Lists.History(App.Days.Today, shownDate));
    }

    // ---- Today ----

    private void BuildToday()
    {
        var column = Scroll(Body);
        column.AddView(fresh = Button("Show the new picks", () =>
        {
            FillToday(anyDay: true);
            // This button goes away, so TalkBack is taken to the top of the new list.
            Focus(count);
        }));
        fresh.Visibility = ViewStates.Gone;
        column.AddView(count = Heading(""));
        column.AddView(todayRows = Column());
        FillToday(anyDay: true);
    }

    /// <param name="anyDay">False keeps the day that is showing, so a list never changes under someone who is reading it.</param>
    private void FillToday(bool anyDay)
    {
        DayPicks? day = null;
        if (anyDay)
        {
            if (Services.Try(() => day = App.Days.Ready()) is { } trouble) Say(trouble);
            shownDate = day?.Date ?? App.Days.Today;
            if (fresh != null) fresh.Visibility = ViewStates.Gone;
        }
        else day = App.Library.Day(shownDate);
        if (day?.Missing().Any() != false) wasMissing = true;
        if (day != null && tab == 0) App.Keeper.Seen(day);
        if (todayRows == null) return;
        string date = shownDate.ToString("D");
        if (count!.Text != date) count.Text = date;
        var rows = App.Lists.Today(day, shownDate);
        while (today.Count > rows.Count) { todayRows.RemoveView(today[^1]); today.RemoveAt(today.Count - 1); }
        for (int at = 0; at < rows.Count; at++)
        {
            if (at == today.Count) { var row = new PickRow(this, PickMenu.Place.Today); today.Add(row); todayRows.AddView(row); }
            today[at].Show(rows[at]);
        }
        if (anyDay && rows.Select(row => row.Pick).OfType<Pick>().ToArray() is { Length: > 0 } picks) _ = App.Learn(picks);
    }

    // ---- Finds ----

    private void BuildFinds()
    {
        var column = Column();
        Body.AddView(column);
        var words = new EditText(this) { Hint = "Search your finds", InputType = InputTypes.ClassText };
        words.SetSingleLine(true);
        words.Text = search;
        words.AfterTextChanged += (_, _) => { search = words.Text ?? ""; FillFinds(); };
        column.AddView(words);
        string[] kinds = ["Everything", "Songs", "Artists", "Albums"];
        Button? show = null;
        show = Button("Show: " + kinds[kind], () => Choose("Show", [.. kinds.Select((name, at) => (name, (Action)(() => { kind = at; show!.Text = "Show: " + name; FillFinds(); })))]));
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { show, Button("Add from a friend", () => AddFromFriend(null)), Button("Export", Export) })
        {
            button.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
            row.AddView(button, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1));
        }
        var above = Column();
        above.AddView(row);
        above.AddView(count = Heading(""));
        Long(column, above, list = new(this, PickMenu.Place.Finds));
        FillFinds();
    }

    private void FillFinds()
    {
        if (tab != 1 || list == null) return;
        var rows = App.Lists.Finds(search, kind == 0 ? null : (PickKind)(kind - 1), "Nothing is saved yet. Open a pick and choose Save to Finds.");
        int found = rows.Count(row => row.Pick != null);
        string text = found == 1 ? "1 find" : $"{found} finds";
        if (count!.Text != text) count.Text = text;
        list.Set(rows);
    }

    private void AddFromFriend(string? text)
    {
        if (!App.Library.HasChoices) { Tell("Add a find from a friend", "Start the app first, and then share your friend's message to it again."); return; }
        if (text == null && ((Android.Content.ClipboardManager)GetSystemService(ClipboardService)!).PrimaryClip is { ItemCount: > 0 } clip) text = clip.GetItemAt(0)!.CoerceToText(this);
        if (FindMessage.Read(text ?? "", App.Genres, App.Countries) is not { } got)
        {
            Tell("Add a find from a friend", "No find was found. Copy your friend's whole message, down to its last line, and then choose this again. Or share the message to " + AppInfo.Name + ".");
            return;
        }
        string name = Picker.NameOf(got.Pick.Kind, got.Pick.Title, got.Pick.ArtistName), from = got.From == "" ? "a friend" : got.From;
        if (App.Library.HasFind(got.Pick)) { Tell("Add a find from a friend", $"{name} is already in your finds."); return; }
        Box("Add this to your finds?", $"{ShareText.Line(got.Pick)}\nFrom {from}{(got.Note == "" ? "" : ", who says: " + got.Note)}").SetPositiveButton("Add", (_, _) =>
        {
            if (!Save(() => App.Library.SaveFinds(App.Library.Finds.Append(new(got.Pick, App.Days.Today, got.Note, from))))) return;
            Go(1);
            Say($"Added to Finds: {name}, from {from}.");
        })!.SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    private void Export()
    {
        if (App.Library.Finds.Count == 0) { Say("There are no finds to export yet."); return; }
        void Ask(int code, string type, string name)
        {
            var make = new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable)!.SetType(type)!.PutExtra(Intent.ExtraTitle, name);
            try { StartActivityForResult(make, code); }
            catch (ActivityNotFoundException) { Say("This phone has nowhere to save a file."); }
        }
        Choose("Export finds", [("As text", () => Ask(ExportText, "text/plain", "My finds.txt")), ("As a spreadsheet, CSV", () => Ask(ExportSheet, "text/csv", "My finds.csv"))]);
    }

    protected override void OnActivityResult(int code, Result result, Intent? data)
    {
        base.OnActivityResult(code, result, data);
        if (result != Result.Ok || data?.Data is not { } place) return;
        // Android may have ended the app meanwhile, and then the finds are not read yet.
        if (Shown) Write(code, place); else exporting = (code, place);
    }

    private void Write(int code, Android.Net.Uri place)
    {
        exporting = null;
        string text = code == ExportSheet ? FindsExport.Csv(App.Library.Finds) : FindsExport.Text(App.Library.Finds);
        if (!Save(() =>
        {
            using var file = ContentResolver!.OpenOutputStream(place, "wt") ?? throw new IOException("The file could not be opened.");
            file.Write([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)]);
        })) return;
        Say("Exported.");
    }

    // ---- History ----

    private void BuildHistory()
    {
        var column = Column();
        Body.AddView(column);
        var above = Column();
        if (App.Lists.StreakText(App.Days.Today) is { Length: > 0 } streak) above.AddView(Text(streak));
        above.AddView(Button("Your music journey", () => TextActivity.Open(this, "Your music journey", Journey.Text(App.Library, App.Genres, App.Days.Today))));
        above.AddView(Heading("Earlier days"));
        Long(column, above, list = new(this, PickMenu.Place.History));
        list.Set(App.Lists.History(App.Days.Today, shownDate));
    }

    // ---- Settings ----

    private Button SettingsRow(string page) => Live(() => $"{page}: {SettingsActivity.Now(App, page)}", () => SettingsActivity.Open(this, page));

    private Button Live(Func<string> text, Action run)
    {
        var button = Button(text(), run);
        settings.Add((button, text));
        return button;
    }

    private void BuildSettings()
    {
        var column = Scroll(Body);
        column.AddView(Text(SettingsText.StartsNext));
        foreach (string page in SettingsActivity.Pages) column.AddView(SettingsRow(page));
        column.AddView(Live(() => App.Library.Blocks.Count == 0 ? "Never again list: empty" : $"Never again list: {App.Library.Blocks.Count}", () => StartActivity(new Intent(this, typeof(BlockedActivity)))));
        column.AddView(Live(() => SyncPage.Summary(App.Syncing), () => SyncActivity.Open(this)));
        column.AddView(Heading("About the app"));
        column.AddView(Button("How it works", () => TextActivity.Open(this, "How it works", Help)));
        column.AddView(Button("Check for updates", () => _ = LookForUpdate(true)));
        column.AddView(Button(WhatsNew.Title, () => TextActivity.Open(this, WhatsNew.Title, WhatsNew.Now("Android", App.Version))));
        column.AddView(Button("About " + AppInfo.Name, () => TextActivity.Open(this, "About", AppInfo.AboutVersion(App.Version.ToString()))));
        column.AddView(Button(AppInfo.TipText, () => { if (Browse(AppInfo.Donate)) Write(AppInfo.DonateOpened); else Say("Nothing on this phone can open that link."); }));
    }

    private const string Help = """
        Each day:
        The Today tab has your picks. They come at midnight, or at the time you choose in Settings, and stay as they are.
        Double tap a pick to open it. Its page tells why it was picked and has a button for everything you can do.
        With TalkBack:
        You do not have to open a pick to use it. While you are on it, open TalkBack's actions, for example by swiping up then right, or by tapping with three fingers. Play preview is the first one.
        Messages, such as "Saved to Finds", are said by themselves. They are also written above the tabs.
        While a preview plays, the Stop preview button is just above the tabs.
        Finds:
        Save to Finds keeps a pick with a note, if you want one.
        Send to a friend makes a message for any app. If your friend has the app, on a phone or on Windows, they can add it to their finds.
        When you get such a message, share it to this app. Or copy it, and choose Add from a friend on the Finds tab.
        While the app is closed:
        A notification can tell you about new picks. Turn it on in Settings, under App. Android sometimes holds it back for a while to save battery.
        More than one device:
        Sync with other devices, in Settings, keeps your finds, picks and choices the same on all of them.
        Without syncing, your finds, history and settings stay on this phone, and removing the app removes them.
        """;

    // ---- New versions ----

    private async Task LookForUpdate(bool asked)
    {
        long now = System.Environment.TickCount64;
        if (!asked && (now < nextCheck || !App.Library.Choices.CheckUpdates)) return;
        // Once a day, or sooner when GitHub could not be reached.
        nextCheck = now + (long)TimeSpan.FromDays(1).TotalMilliseconds;
        if (asked) Say("Checking for updates.");
        GitHubOffer? offer;
        try { offer = await App.CheckUpdate(); }
        catch (SourceException)
        {
            nextCheck = now + (long)BetweenTries.TotalMilliseconds;
            if (asked && !IsDestroyed) Say("GitHub could not be reached. Try again in a moment.");
            return;
        }
        if (offer == null) { if (asked && !IsDestroyed) Say($"You have the newest version, {App.Version}."); return; }
        if (!asked && offer.Version == told) return;
        // When this screen was made again meanwhile, the new one tells about it.
        offered = offer;
        if (!IsDestroyed && !IsFinishing) Offer();
    }

    /// <summary>Tells about a new version, but never on top of something else that is open.</summary>
    private void Offer()
    {
        if (offered is not { } offer || !ticking || !HasWindowFocus) return;
        offered = null;
        told = offer.Version;
        Box($"Version {offer.Version} is available", WhatsNew.Plain(offer.Notes) + "\n\nThe download opens in your browser. Open the file when it is done, and Android installs it over this version. Your finds and settings stay.")
            .SetPositiveButton("Download", (_, _) => { if (!Browse(offer.Download)) Say("Nothing on this phone can open that link."); })!.SetNegativeButton("Later", (_, _) => { })!.Show();
    }

    protected override void Back() { if (tab > 0) Go(0); else MoveTaskToBack(true); }
}
