using Android.Content.PM;
using Configuration = Android.Content.Res.Configuration;
using UiMode = Android.Content.Res.UiMode;
using Android.Graphics;
using Android.Util;
using Android.Views.Accessibility;
using Action = System.Action;

namespace DailyFinds;

/// <summary>One screen: a title, its content, and a line at the bottom that TalkBack says when it changes.</summary>
public abstract class Screen : Activity
{
    internal const ConfigChanges Kept = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode | ConfigChanges.Navigation | ConfigChanges.Touchscreen;
    private LinearLayout root = null!, foot = null!;
    // One is said by TalkBack when it changes and the other never is. Only one has text.
    private TextView said = null!, written = null!;
    private Button stop = null!;
    private bool listening;
    private (int, UiMode) look;

    internal Services App { get; private set; } = null!;
    /// <summary>Everything between the title and the line at the bottom.</summary>
    internal FrameLayout Body { get; private set; } = null!;
    /// <summary>For what stays at the very bottom, such as the tabs.</summary>
    internal LinearLayout Foot => foot;
    internal bool Shown { get; private set; }
    /// <summary>Android closed this screen and brings it back, with the message that first opened it.</summary>
    protected bool Again => Saved != null;
    protected Bundle? Saved { get; private set; }

    protected sealed override async void OnCreate(Bundle? saved)
    {
        look = Look();
        SetTheme(Preferences.GetInt("appearance", 0) switch { 1 => Resource.Style.Main_Light, 2 => Resource.Style.Main_Dark, _ => Resource.Style.Main });
        base.OnCreate(saved);
        Saved = saved;
        root = Column();
        root.SetFitsSystemWindows(true);
        Body = new(this);
        said = Text("");
        said.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        written = Text("");
        var line = new FrameLayout(this);
        line.AddView(said);
        line.AddView(written);
        stop = Button("Stop preview", () => App.Previews.Stop());
        stop.Visibility = ViewStates.Gone;
        foot = Column();
        root.AddView(Body, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        root.AddView(stop);
        root.AddView(line);
        root.AddView(foot);
        SetContentView(root);
        // The keyboard takes much of a small screen, and then the lists need the room.
        root.ViewTreeObserver!.GlobalLayout += (_, _) =>
        {
            var wanted = OperatingSystem.IsAndroidVersionAtLeast(30) && root.RootWindowInsets?.IsVisible(WindowInsets.Type.Ime()) == true ? ViewStates.Gone : ViewStates.Visible;
            if (foot.Visibility != wanted) foot.Visibility = wanted;
        };
        if (!IsTaskRoot && this is not MainActivity) ActionBar?.SetDisplayHomeAsUpEnabled(true);
        if (!MainApp.Ready.IsCompleted) Body.AddView(Text("Opening..."));
        App = await MainApp.Ready;
        if (IsDestroyed) return;
        if (MainApp.OnScreen) _ = App.Syncing.Wake();
        if (Saves) { Editing++; counted = true; App.Syncing.Received += Outdated; }
        Body.RemoveAllViews();
        Shown = true;
        Build();
        Listen(true);
        if (Resumed) Came();
    }

    /// <summary>How many screens are open that save what they showed. What other devices send waits for them.</summary>
    internal static int Editing { get; private set; }
    /// <summary>Whether this is such a screen.</summary>
    protected virtual bool Saves => false;
    private bool counted, outdated;

    // Only comes while the app is not on the screen. What this page still shows must not be saved over it later.
    private void Outdated(bool today)
    {
        // A find or a day that came in changes nothing here, and then everything stays as it was left.
        if (MainApp.Left is var (choices, blocks) && choices == App.Choices && ReferenceEquals(blocks, App.Library.Blocks)) return;
        outdated = true;
        Forget();
    }
    /// <summary>What was kept of the choices is not what is saved any more.</summary>
    protected virtual void Forget() { }

    protected override void OnDestroy()
    {
        if (counted) { Editing--; counted = false; App.Syncing.Received -= Outdated; }
        base.OnDestroy();
    }

    internal ISharedPreferences Preferences => GetSharedPreferences("app", FileCreationMode.Private)!;

    /// <summary>Makes the content. The saved files have been read by then.</summary>
    protected abstract void Build();
    /// <summary>The screen is there, or is there again.</summary>
    protected virtual void Came() { }
    /// <summary>What is saved has changed.</summary>
    internal virtual void Reload() => Refresh();
    /// <summary>Something learned about an artist may change what is written here.</summary>
    protected virtual void Refresh() { }

    /// <summary>The pick this screen already has its own stop button for.</summary>
    protected virtual string? HasStop => null;

    // Light or dark as chosen in the app, and as the phone is now.
    private (int, UiMode) Look() => (Preferences.GetInt("appearance", 0), Resources!.Configuration!.UiMode & UiMode.NightMask);

    /// <summary>The main screen stays for days, so it is made again when light or dark changes. Not while a box is open in front of it, which would be lost.</summary>
    private void FollowLook() { if (Shown && this is MainActivity && HasWindowFocus && look != Look()) Recreate(); }
    public override void OnWindowFocusChanged(bool hasFocus) { base.OnWindowFocusChanged(hasFocus); if (hasFocus) FollowLook(); }
    public override void OnConfigurationChanged(Configuration newConfig) { base.OnConfigurationChanged(newConfig); FollowLook(); }

    private bool Resumed;
    protected override void OnResume() { base.OnResume(); Resumed = true; if (Shown) Came(); }
    protected override void OnPause() { Resumed = false; base.OnPause(); }
    protected override void OnStart()
    {
        base.OnStart();
        if (!Shown) return;
        Listen(true);
        if (outdated)
        {
            outdated = false;
            Body.RemoveAllViews();
            Build();
        }
        else if (!Saves) Reload();
    }
    protected override void OnStop() { Listen(false); base.OnStop(); }

    private void Listen(bool on)
    {
        if (App == null || on == listening) return;
        listening = on;
        if (on) { App.Learned += Learned; App.Previews.Changed += Playing; App.Previews.Failed += Broken; App.Syncing.Received += CameIn; Playing(); }
        else { App.Learned -= Learned; App.Previews.Changed -= Playing; App.Previews.Failed -= Broken; App.Syncing.Received -= CameIn; }
    }

    private void Learned(string? warning) { Refresh(); if (warning != null && Resumed) Say(warning); }
    private void CameIn(bool today) { if (!Saves && !IsDestroyed) Reload(); }
    private void Broken() { if (Resumed) Say("This preview could not be played."); }

    private void Playing()
    {
        // The sound stops when the screen goes off, which is far sooner than a whole song ends.
        if (App.Previews.Whole) Window!.AddFlags(WindowManagerFlags.KeepScreenOn); else Window!.ClearFlags(WindowManagerFlags.KeepScreenOn);
        stop.Visibility = App.Previews.Id == null || App.Previews.Id == HasStop ? ViewStates.Gone : ViewStates.Visible;
        if (App.Previews.Id == null && (Line.StartsWith("Playing ", StringComparison.Ordinal) || ShareText.IsLooking(Line))) Write("");
        Refresh();
    }

    /// <summary>Puts a message on the line at the bottom, and has TalkBack say it.</summary>
    internal void Say(string text)
    {
        // The same text again would not be said.
        if (said.Text == text) text += "\u00A0";
        written.Text = "";
        said.Text = text;
    }

    /// <summary>The same without speech, which would talk over the music.</summary>
    internal void Write(string text)
    {
        said.Text = "";
        written.Text = text;
    }

    internal string Line => said.Text is { Length: > 0 } text ? text : written.Text ?? "";

    public override bool OnOptionsItemSelected(IMenuItem item)
    {
        if (item.ItemId != Android.Resource.Id.Home) return base.OnOptionsItemSelected(item);
        Back();
        return true;
    }

    public sealed override void OnBackPressed() => Back();
    protected virtual void Back() => Finish();

    // ---- Parts ----

    internal int Dp(int size) => (int)(size * Resources!.DisplayMetrics!.Density + 0.5f);

    internal LinearLayout Column() => new(this) { Orientation = Orientation.Vertical };

    internal LinearLayout Scroll(ViewGroup into)
    {
        var column = Column();
        column.SetPadding(0, Dp(8), 0, Dp(24));
        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(column);
        into.AddView(scroll, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return column;
    }

    internal TextView Text(string text)
    {
        var view = new TextView(this) { Text = text };
        view.SetTextSize(ComplexUnitType.Sp, 16);
        Dark(view);
        view.SetPadding(Dp(16), Dp(8), Dp(16), Dp(8));
        return view;
    }

    /// <summary>The strongest text colour. The usual one is too pale for some people.</summary>
    internal void Dark(TextView view)
    {
        using var look = Theme!.ObtainStyledAttributes([Android.Resource.Attribute.TextColorPrimary]);
        if (look.GetColorStateList(0) is { } colour) view.SetTextColor(colour);
    }

    internal TextView Heading(string text)
    {
        var view = Text(text);
        view.SetTextSize(ComplexUnitType.Sp, 18);
        view.SetTypeface(null, TypefaceStyle.Bold);
        view.SetPadding(Dp(16), Dp(16), Dp(16), Dp(8));
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) view.AccessibilityHeading = true;
        return view;
    }

    internal Button Button(string text, Action run)
    {
        var button = new Button(this) { Text = text };
        button.SetAllCaps(false);
        button.SetMinHeight(Dp(48));
        button.SetTextSize(ComplexUnitType.Sp, 16);
        button.Click += (_, _) => run();
        return button;
    }

    internal CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var box = new CheckBox(this) { Text = text, Checked = on };
        Tall(box);
        box.Click += (_, _) => changed(box.Checked);
        return box;
    }

    internal RadioGroup Radios<T>(IEnumerable<(T Value, string Text)> options, T now, Action<T> changed)
    {
        var group = new RadioGroup(this);
        foreach (var (value, text) in options)
        {
            var button = new RadioButton(this) { Id = View.GenerateViewId(), Text = Plain(text) };
            Tall(button);
            group.AddView(button, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            button.Checked = EqualityComparer<T>.Default.Equals(value, now);
            button.Click += (_, _) => changed(value);
        }
        return group;
    }

    private void Tall(CompoundButton button)
    {
        button.SetMinHeight(Dp(48));
        button.SetTextSize(ComplexUnitType.Sp, 16);
        var space = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = Dp(12), RightMargin = Dp(12) };
        button.LayoutParameters = space;
    }

    /// <summary>The shared words mark keys for Windows with an ampersand.</summary>
    internal static string Plain(string text) => text.Replace("&", "");

    /// <summary>A long list. What goes above it scrolls along, so it never pushes the list off a small screen.</summary>
    internal ListView Long(LinearLayout into, View above, IListAdapter rows)
    {
        // The rows answer taps and keys themselves.
        var list = new ListView(this) { ItemsCanFocus = true };
        list.AddHeaderView(above, null, true);
        list.Adapter = rows;
        into.AddView(list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        return list;
    }

    /// <summary>Takes TalkBack somewhere, when what it was on is gone.</summary>
    internal static void Focus(View? view) => view?.PostDelayed(() => view.PerformAccessibilityAction(Android.Views.Accessibility.Action.AccessibilityFocus, null), 400);

    // ---- Boxes ----

    internal void Tell(string title, string text) => Box(title, text).SetPositiveButton("OK", (_, _) => { })!.Show();

    internal AlertDialog.Builder Box(string title, string? text = null)
    {
        var box = new AlertDialog.Builder(this);
        box.SetTitle(title);
        if (text != null) box.SetMessage(text.ReplaceLineEndings("\n"));
        return box;
    }

    internal void Choose(string title, IReadOnlyList<(string Text, Action Run)> options) =>
        Box(title).SetItems([.. options.Select(option => option.Text)], (_, chosen) => options[chosen.Which].Run())!.SetNegativeButton("Cancel", (_, _) => { })!.Show();

    /// <summary>Asks for one or two lines of text.</summary>
    internal void Write(string title, string? above, IReadOnlyList<(string Label, string Now, int Most)> fields, string ok, Action<string[]> done)
    {
        var column = Column();
        column.SetPadding(Dp(8), Dp(8), Dp(8), 0);
        if (above != null) column.AddView(Text(above));
        var boxes = fields.Select(field =>
        {
            var label = Text(field.Label);
            var box = new EditText(this) { Id = View.GenerateViewId(), Text = field.Now, Hint = field.Label };
            box.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagCapSentences | Android.Text.InputTypes.TextFlagMultiLine;
            box.SetFilters([new Android.Text.InputFilterLengthFilter(field.Most)]);
            label.LabelFor = box.Id;
            column.AddView(label);
            column.AddView(box);
            return box;
        }).ToArray();
        var scroll = new ScrollView(this);
        scroll.AddView(column);
        Box(title).SetView(scroll)!.SetPositiveButton(ok, (_, _) => done([.. boxes.Select(box => box.Text!.Trim())]))!.SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    /// <returns>False when nothing on the phone can open it.</returns>
    internal bool Start(Intent intent)
    {
        try { StartActivity(intent); return true; }
        catch (Exception error) when (error is ActivityNotFoundException or Java.Lang.SecurityException) { return false; }
    }

    internal bool Browse(Uri address) => Start(new Intent(Intent.ActionView, Android.Net.Uri.Parse(address.AbsoluteUri)).AddFlags(ActivityFlags.NewTask));

    internal bool Save(Action save)
    {
        if (Services.Try(save) is not { } trouble) return true;
        // A page that is closing, as when a notification is opened, can no longer show a box.
        if (!IsFinishing) Tell("Not saved", trouble);
        return false;
    }
}

/// <summary>A pick, or a place where one is still missing. One stop for TalkBack, with everything it can do in the actions menu.</summary>
internal sealed class PickRow : TextView
{
    private readonly Screen screen;
    private readonly PickMenu.Place place;

    internal PickRow(Screen screen, PickMenu.Place place) : base(screen)
    {
        this.screen = screen;
        this.place = place;
        SetTextSize(ComplexUnitType.Sp, 18);
        SetPadding(screen.Dp(16), screen.Dp(14), screen.Dp(16), screen.Dp(14));
        SetMinHeight(screen.Dp(56));
        screen.Dark(this);
        Gravity = GravityFlags.CenterVertical;
        LayoutParameters = new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        Click += (_, _) => { if (Entry?.Pick != null) PickActivity.Open(screen, Entry, place); };
        SetAccessibilityDelegate(new Actions(this));
    }

    internal PickEntry? Entry { get; private set; }

    internal void Show(PickEntry entry)
    {
        Entry = entry;
        if (Text != entry.Text) Text = entry.Text;
        bool real = entry.Pick != null;
        if (Clickable != real || Background == null && real)
        {
            var look = new TypedValue();
            screen.Theme!.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, look, true);
            if (real) SetBackgroundResource(look.ResourceId); else Background = null;
        }
        Clickable = real;
        // Rows without a pick must still be readable.
        Focusable = true;
    }

    private sealed class Actions(PickRow row) : View.AccessibilityDelegate
    {
        // Custom actions need numbers in the range of the app's own resources, and must keep them while the menu is open.
        private const int First = 0x7E000000;
        private static readonly List<string> Known = [];

        private static int Number(string text)
        {
            int at = Known.IndexOf(text);
            if (at < 0) { at = Known.Count; Known.Add(text); }
            return First + at;
        }

        public override void OnInitializeAccessibilityNodeInfo(View host, AccessibilityNodeInfo info)
        {
            base.OnInitializeAccessibilityNodeInfo(host, info);
            if (row.Entry is not { Pick: not null } entry) return;
            info.AddAction(new AccessibilityNodeInfo.AccessibilityAction((int)Android.Views.Accessibility.Action.Click, "open"));
            foreach (var (_, text, _) in PickMenu.For(row.screen, entry, row.place)) info.AddAction(new AccessibilityNodeInfo.AccessibilityAction(Number(text), text));
        }

        public override bool PerformAccessibilityAction(View host, Android.Views.Accessibility.Action action, Bundle? args)
        {
            int at = (int)action - First;
            if (at < 0 || at >= Known.Count || row.Entry is not { Pick: not null } entry) return base.PerformAccessibilityAction(host, action, args);
            var item = PickMenu.For(row.screen, entry, row.place).FirstOrDefault(item => item.Text == Known[at]);
            item.Run?.Invoke();
            return item.Run != null;
        }
    }
}

/// <summary>Picks in a list that can be long.</summary>
internal sealed class PickAdapter(Screen screen, PickMenu.Place place) : BaseAdapter<PickEntry>
{
    private IReadOnlyList<PickEntry> rows = [];
    public override int Count => rows.Count;
    public override PickEntry this[int position] => rows[position];
    public override long GetItemId(int position) => position;
    public override View GetView(int position, View? old, ViewGroup? parent)
    {
        var row = old as PickRow ?? new(screen, place);
        row.Show(rows[position]);
        return row;
    }

    internal void Set(IReadOnlyList<PickEntry> next)
    {
        if (rows.SequenceEqual(next)) return;
        rows = next;
        NotifyDataSetChanged();
    }
}
