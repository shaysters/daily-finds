using System.Collections.Immutable;
using System.Globalization;
using Android;
using Android.Content.PM;

namespace DailyFinds;

/// <summary>One page of the settings. Everything is saved when the page is left.</summary>
[Activity(ConfigurationChanges = Kept)]
public sealed class SettingsActivity : Screen
{
    internal static readonly string[] Pages = ["Picks", "Genres", "Countries", "Eras", "Music", "Platforms", "App"];
    private const int AskNotify = 1;
    protected override bool Saves => true;
    private Choices choices = null!;
    private string page = "";
    private CheckBox? notify;
    private Button? places;
    private LinearLayout? held;
    private bool warned;

    internal static void Open(Screen from, string page) => from.StartActivity(page == "Genres" ? TickActivity.For(from, "Genres", null) : new Intent(from, typeof(SettingsActivity)).PutExtra("page", page));

    /// <summary>What is chosen on a page, in a few words.</summary>
    internal static string Now(Services app, string page)
    {
        var now = app.Choices;
        string Some<T>(IReadOnlyCollection<T> chosen, int all, Func<T, string> name) => chosen.Count == all ? "all" : chosen.Count > 3 ? $"{chosen.Count} of {all}" : string.Join(", ", chosen.Select(name));
        return page switch
        {
            "Picks" => string.Join(", ", now.Kinds.Order().Select(kind => kind.ToString().ToLowerInvariant())) + (now.OnThisDay ? ", on this day" : "") + ", at " + When(now),
            "Genres" => now.AllGenres ? "all" : $"{now.GenreIds.Count} of {app.Genres.All.Count}",
            "Countries" => now.AllCountries ? "all" : $"{now.CountryCodes.Count} of {app.Countries.All.Count}",
            "Eras" => Some([.. now.Eras.Order()], Choices.EveryEra.Count, SettingsText.Era),
            "Music" => Plain(SettingsText.Popularities.First(row => row.Value == now.Popularity).Text).Split(':')[0].ToLowerInvariant() + ", " + Plain(SettingsText.Lyrics.First(row => row.Value == now.Lyrics).Text).ToLowerInvariant(),
            "Platforms" => Some(now.Platforms, Platforms.Names.Count, name => name),
            _ => !now.Notify ? "notification off" : app.Keeper.Allowed ? "notification on" : "notification on, but held back by Android's settings"
        };
    }

    private static string When(Choices choices) => choices.NewDayAt == TimeOnly.MinValue ? "midnight" : choices.NewDayAt.ToString("t");

    protected override void Build()
    {
        page = Intent!.GetStringExtra("page") ?? "App";
        choices = App.Choices;
        Title = page;
        var column = Scroll(Body);
        switch (page)
        {
            case "Picks": Picks(column); break;
            case "Countries": Countries(column); break;
            case "Eras":
                column.AddView(Heading("Music from"));
                foreach (int era in Choices.EveryEra) column.AddView(Check(SettingsText.Era(era), choices.Eras.Contains(era), on => choices = choices with { Eras = on ? choices.Eras.Add(era) : choices.Eras.Remove(era) }));
                break;
            case "Music":
                column.AddView(Heading("How well known"));
                column.AddView(Radios(SettingsText.Popularities, choices.Popularity, value => choices = choices with { Popularity = value }));
                column.AddView(Heading("Lyrics"));
                column.AddView(Radios(SettingsText.Lyrics, choices.Lyrics, value => choices = choices with { Lyrics = value }));
                column.AddView(Text(SettingsText.LyricsNote));
                column.AddView(Heading("AI artists"));
                column.AddView(Radios(SettingsText.Ai, choices.Ai, value => choices = choices with { Ai = value }));
                column.AddView(Text(SettingsText.AiNote));
                column.AddView(Heading(SettingsText.FreeTitle));
                column.AddView(Radios(SettingsText.Free, choices.Free, value => choices = choices with { Free = value }));
                column.AddView(Text(SettingsText.FreeNote));
                break;
            case "Platforms": PlatformsPage(column); break;
            default: AppPage(column); break;
        }
    }

    private void Picks(LinearLayout column)
    {
        column.AddView(Heading("Each day, give me"));
        foreach (var kind in Enum.GetValues<PickKind>())
            column.AddView(Check(kind switch { PickKind.Song => "A song", PickKind.Artist => "An artist", _ => "An album" }, choices.Kinds.Contains(kind),
                on => choices = choices with { Kinds = [.. on ? choices.Kinds.Append(kind).Distinct().Order() : choices.Kinds.Where(row => row != kind)] }));

        column.AddView(Check(Plain(SettingsText.OnThisDay), choices.OnThisDay, on => choices = choices with { OnThisDay = on }));

        column.AddView(Heading("When should new picks come?"));
        // Nine in the morning is only a first suggestion.
        var chosen = choices.NewDayAt == TimeOnly.MinValue ? new(9, 0) : choices.NewDayAt;
        Button? time = null;
        time = Button("Time: " + chosen.ToString("t"), () => new TimePickerDialog(this, (_, set) =>
        {
            chosen = new(set.HourOfDay, set.Minute);
            time!.Text = "Time: " + chosen.ToString("t");
            choices = choices with { NewDayAt = chosen };
        }, chosen.Hour, chosen.Minute, Android.Text.Format.DateFormat.Is24HourFormat(this)).Show());
        time.Visibility = choices.NewDayAt == TimeOnly.MinValue ? ViewStates.Gone : ViewStates.Visible;
        column.AddView(Radios([(true, "At midnight, your time"), (false, "At a time I choose")], choices.NewDayAt == TimeOnly.MinValue, midnight =>
        {
            time.Visibility = midnight ? ViewStates.Gone : ViewStates.Visible;
            choices = choices with { NewDayAt = midnight ? TimeOnly.MinValue : chosen };
        }));
        column.AddView(time);

        column.AddView(Heading("Surprise days"));
        foreach (int number in Enumerable.Range(1, 7))
        {
            var day = (DayOfWeek)(number % 7);
            column.AddView(Check(CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(day), choices.SurpriseOn.Contains(day), on => choices = choices with { SurpriseOn = on ? choices.SurpriseOn.Add(day) : choices.SurpriseOn.Remove(day) }));
        }
        column.AddView(Text(SettingsText.SurpriseNote));
    }

    private void Countries(LinearLayout column)
    {
        column.AddView(places = Button("", () => { Keep(); StartActivity(TickActivity.For(this, "Countries", null)); }));
        column.AddView(Check(Plain(SettingsText.Local), choices.LocalArtists, on => choices = choices with { LocalArtists = on }));
        column.AddView(Check(Plain(SettingsText.Native), choices.NativeLanguage, on => choices = choices with { NativeLanguage = on }));
        column.AddView(Text(SettingsText.CountryNote));
    }

    protected override void Came()
    {
        Held();
        if (places == null) return;
        // They were changed on the page this one opened.
        choices = choices with { AllCountries = App.Choices.AllCountries, CountryCodes = App.Choices.CountryCodes };
        places.Text = "Choose countries and regions: " + Now(App, "Countries");
    }

    private void PlatformsPage(LinearLayout column)
    {
        Button? main = null;
        column.AddView(Heading("Platforms I use"));
        foreach (string platform in Platforms.Names)
            column.AddView(Check(platform, choices.Platforms.Contains(platform), on =>
            {
                string[] next = [.. Platforms.Names.Where(name => name == platform ? on : choices.Platforms.Contains(name))];
                choices = choices with { Platforms = next, DefaultPlatform = next.Contains(choices.DefaultPlatform) ? choices.DefaultPlatform : next.FirstOrDefault() ?? choices.DefaultPlatform };
                main!.Text = "Open picks in: " + choices.DefaultPlatform;
            }));
        column.AddView(main = Button("Open picks in: " + choices.DefaultPlatform, () => Choose("Open picks in", [.. choices.Platforms.Select(platform => (platform, (Action)(() =>
        {
            choices = choices with { DefaultPlatform = platform };
            main!.Text = "Open picks in: " + platform;
        })))])));
        column.AddView(Text("Links open in the platform's own app if you have it, and in your browser if not."));
    }

    private void AppPage(LinearLayout column)
    {
        column.AddView(notify = Check("Show a notification when the day's new picks come", choices.Notify, on =>
        {
            choices = choices with { Notify = on };
            Held();
            if (on && OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted) RequestPermissions([Manifest.Permission.PostNotifications], AskNotify);
        }));
        column.AddView(held = Column());
        held.AddView(Text("Android's own settings hold this app's notifications back at the moment."));
        held.AddView(Button("Open Android's notification settings", () => { if (!Start(new Intent(Android.Provider.Settings.ActionAppNotificationSettings).PutExtra(Android.Provider.Settings.ExtraAppPackage, PackageName))) Say("Android's settings could not be opened."); }));
        Held();
        column.AddView(Text("It comes without sound if your new picks come between midnight and 6 in the morning."));
        column.AddView(Check("Check for updates by itself", choices.CheckUpdates, on => choices = choices with { CheckUpdates = on }));
        column.AddView(Check("Show my listening streak in History", choices.ShowStreak, on => choices = choices with { ShowStreak = on }));
        column.AddView(Heading("Appearance"));
        column.AddView(Radios([(AppearanceMode.System, "Same as the phone"), (AppearanceMode.Light, "Light"), (AppearanceMode.Dark, "Dark")], choices.Appearance, value =>
        {
            choices = choices with { Appearance = value };
            Preferences.Edit()!.PutInt("appearance", (int)value)!.Apply();
            Say("The new appearance is used from the next screen you open.");
        }));
    }

    private void Held() { if (held != null) held.Visibility = choices.Notify && !App.Keeper.Allowed ? ViewStates.Visible : ViewStates.Gone; }

    public override void OnRequestPermissionsResult(int code, string[] permissions, Permission[] results)
    {
        base.OnRequestPermissionsResult(code, permissions, results);
        Held();
        if (code != AskNotify || results.Length > 0 && results[0] == Permission.Granted || notify == null) return;
        notify.Checked = false;
        choices = choices with { Notify = false };
        Held();
        Tell("Notifications are not allowed", $"Android does not let {AppInfo.Name} show notifications. You can allow them in Android's settings, under Apps, and then turn this on again.");
    }

    /// <summary>Only the parts of this page, so nothing chosen elsewhere is undone.</summary>
    private bool Keep()
    {
        if (choices == App.Choices || choices.Problem != null && App.Choices.Problem == null) return true;
        return Save(() => App.Change(choices with { SenderName = App.Choices.SenderName }));
    }

    protected override void OnPause() { if (Shown) Keep(); base.OnPause(); }

    protected override void Back()
    {
        string? problem = choices.Problem;
        if (problem != null && App.Choices.Problem != problem) { Tell("Almost there", problem); return; }
        // The first time, a problem with saving is told here. After that, going back always works.
        if (!Keep() && !warned) { warned = true; return; }
        Finish();
    }
}

/// <summary>Genres or countries to tick: the families, what is in one, or what a search finds.</summary>
[Activity(ConfigurationChanges = Kept, WindowSoftInputMode = SoftInput.StateHidden | SoftInput.AdjustResize)]
public sealed class TickActivity : Screen
{
    // One set of ticks for the page and the families opened from it.
    private static (string What, TickModel Model)? shared;
    private TickModel model = null!;
    private string what = "", words = "";
    private string? group;
    private Ticks rows = null!;
    private TextView count = null!;
    private bool changed, warned;
    protected override bool Saves => true;
    protected override void Forget() => shared = null;

    internal static Intent For(Context from, string what, string? group)
    {
        if (group == null) shared = null;
        return new Intent(from, typeof(TickActivity)).PutExtra("what", what).PutExtra("group", group);
    }

    private bool Genres => what == "Genres";
    private string One(int number) => Genres ? number == 1 ? "genre" : "genres" : number == 1 ? "place" : "places";

    protected override void Build()
    {
        what = Intent!.GetStringExtra("what") ?? "Genres";
        group = Intent.GetStringExtra("group");
        var choices = App.Choices;
        if (shared is not { } kept || kept.What != what)
            shared = kept = (what, Genres ? TickModel.Of(App.Genres, choices.AllGenres, choices.GenreIds) : TickModel.Of(App.Countries, choices.AllCountries, choices.CountryCodes));
        model = kept.Model;
        changed = false;
        Title = group ?? what;
        var column = Column();
        Body.AddView(column);
        if (group == null)
        {
            var search = new EditText(this) { Hint = Genres ? "Find a genre" : "Find a country or region", InputType = Android.Text.InputTypes.ClassText };
            search.SetSingleLine(true);
            // Still there when the page is made again.
            search.Text = words;
            search.AfterTextChanged += (_, _) => { words = search.Text ?? ""; Fill(); };
            column.AddView(search);
        }
        var both = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (bool on in new[] { true, false })
            both.AddView(Button(on ? "Tick all" : "Tick none", () =>
            {
                if (group == null) model.SetAll(on); else model.SetGroup(group, on);
                changed = true;
                Fill();
                Say(on ? "All ticked." : "None ticked.");
            }), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        var above = Column();
        above.AddView(both);
        above.AddView(count = Heading(""));
        Long(column, above, rows = new(this));
        Fill();
    }

    protected override void Came() => Fill();

    private void Fill()
    {
        IReadOnlyList<TickRow> found = group != null ? model.In(group) : model.Search(words);
        bool families = group == null && string.IsNullOrWhiteSpace(words);
        rows.Set(families ? model.Groups : null, found);
        Counted(families, found);
    }

    private void Counted(bool families, IReadOnlyList<TickRow> found)
    {
        string text = families ? model.TotalText : group != null ? model.GroupText(group) : found.Count == 0 ? "Nothing found" : $"{found.Count} found";
        if (count.Text != text) count.Text = text;
    }

    private void Ticked(TickRow row, bool on)
    {
        int before = model.Chosen.Count();
        model.Set(row.Item.Id, on);
        changed = true;
        int more = Math.Abs(model.Chosen.Count() - before) - 1;
        if (group != null) Counted(false, []);
        if (more <= 0) return;
        rows.NotifyDataSetChanged();
        Say($"{(on ? "Ticked" : "Unticked")}, with {more} {One(more)} under it.");
    }

    protected override void OnPause()
    {
        if (Shown) Keep();
        base.OnPause();
    }

    private bool Keep()
    {
        if (!changed || !model.Chosen.Any()) return true;
        if (!Save(() => App.Change(Next()))) return false;
        changed = false;
        return true;
    }

    private Choices Next()
    {
        var chosen = model.All ? [] : model.Chosen.ToImmutableHashSet();
        return Genres ? App.Choices with { AllGenres = model.All, GenreIds = chosen } : App.Choices with { AllCountries = model.All, CountryCodes = chosen };
    }

    protected override void Back()
    {
        // Someone who ticks one family first unticks everything, so only the first page asks.
        if (group == null && !model.Chosen.Any()) { Tell("Almost there", $"Tick at least one {(Genres ? "genre" : "country or region")}."); return; }
        // What a family page changed and could not save alone is saved here.
        if (group == null) changed = true;
        if (!Keep() && !warned) { warned = true; return; }
        Finish();
    }

    private sealed class Ticks(TickActivity screen) : BaseAdapter<string>
    {
        private IReadOnlyList<string>? groups;
        private IReadOnlyList<TickRow> found = [];
        public override int Count => groups?.Count ?? found.Count;
        public override string this[int position] => groups?[position] ?? found[position].Item.Name;
        public override long GetItemId(int position) => position;
        public override int ViewTypeCount => 2;
        public override int GetItemViewType(int position) => groups == null ? 1 : 0;

        internal void Set(IReadOnlyList<string>? families, IReadOnlyList<TickRow> rows)
        {
            (groups, found) = (families, rows);
            NotifyDataSetChanged();
        }

        public override View GetView(int position, View? old, ViewGroup? parent)
        {
            if (groups != null)
            {
                string group = groups[position];
                var button = old as Button ?? screen.Button("", () => { });
                button.Text = screen.model.GroupText(group);
                button.SetOnClickListener(new Tap(() => screen.StartActivity(For(screen, screen.what, group))));
                return button;
            }
            var row = found[position];
            var box = old as CheckBox ?? new CheckBox(screen);
            box.SetMinHeight(screen.Dp(48));
            box.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
            box.SetPadding(screen.Dp(8 + 16 * (screen.group == null ? 0 : Math.Min(row.Depth, 4))), 0, screen.Dp(16), 0);
            box.Text = row.Under == null ? row.Item.Name : $"{row.Item.Name}, under {row.Under}";
            box.Checked = screen.model.Ticked(row.Item.Id);
            box.SetOnClickListener(new Tap(() => screen.Ticked(row, box.Checked)));
            return box;
        }
    }
}

/// <summary>Everything from "Never again", to change or undo.</summary>
[Activity(ConfigurationChanges = Kept)]
public sealed class BlockedActivity : Screen
{
    private sealed class Row(Block block, Button button) { internal Block Block = block; internal readonly Button Button = button; }

    private readonly List<Row> rows = [];
    protected override bool Saves => true;
    private LinearLayout column = null!;
    private TextView top = null!;

    protected override void Build()
    {
        Title = "Never again list";
        rows.Clear();
        column = Scroll(Body);
        column.AddView(top = Text(""));
        foreach (var block in App.Library.Blocks)
        {
            Row? row = null;
            rows.Add(row = new(block, Button(block.Text, () => Ask(row!))));
            column.AddView(row.Button);
        }
        Top();
    }

    private void Top() => top.Text = rows.Count == 0 ? "Nothing is here." : "Double tap one to change or remove it.";

    private void Ask(Row row)
    {
        void Remove() => Change(row, null);
        if (row.Block.Target is BlockTarget.Artist or BlockTarget.Genre) PickMenu.Wider(this, row.Block, next => Change(row, next), Remove);
        else Box("Never again", row.Block.Text).SetPositiveButton("Remove from this list", (_, _) => Remove())!.SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    /// <param name="next">Null removes it.</param>
    private void Change(Row row, Block? next)
    {
        if (!Save(() => App.Library.SaveBlocks(App.Library.Blocks.Select(block => block == row.Block ? next : block).OfType<Block>()))) return;
        App.Keeper.Forget();
        if (next != null) { row.Block = next; row.Button.Text = next.Text; Say("Saved."); return; }
        int at = rows.IndexOf(row);
        rows.RemoveAt(at);
        column.RemoveView(row.Button);
        Top();
        Focus(rows.Count == 0 ? top : rows[Math.Min(at, rows.Count - 1)].Button);
        Say("Removed.");
    }
}
