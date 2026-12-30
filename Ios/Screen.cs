namespace DailyFinds;

internal enum RowKind { Text, Button, Opens, Pick, Switch, Tick, Choice }

/// <summary>One line of a page.</summary>
/// <param name="Key">Stays the same when the words change, so a line is rewritten where it is.</param>
internal sealed record Row(string Key, string Text, RowKind Kind = RowKind.Text, Action? Run = null, bool On = false, int Depth = 0)
{
    /// <summary>What VoiceOver offers when flicking up or down.</summary>
    internal Func<IReadOnlyList<(string Text, Action Run)>>? Actions { get; init; }
}

internal sealed record Part(string Title, IReadOnlyList<Row> Rows, string Foot = "");

/// <summary>A line of a list. It is one stop for VoiceOver.</summary>
[Register("RowCell")]
internal sealed class RowCell : UITableViewCell
{
    internal const string Name = "row";
    private UISwitch? flip;
    private Row? row;

    [Export("initWithStyle:reuseIdentifier:")]
    public RowCell(UITableViewCellStyle style, NSString? name) : base(style, name!) => IsAccessibilityElement = true;
    internal RowCell(ObjCRuntime.NativeHandle handle) : base(handle) => IsAccessibilityElement = true;

    internal void Show(Row next)
    {
        row = next;
        var look = UIListContentConfiguration.CellConfiguration;
        look.Text = next.Text;
        look.TextProperties.NumberOfLines = 0;
        look.TextProperties.Color = next.Kind == RowKind.Button ? TintColor! : UIColor.Label;
        ContentConfiguration = look;
        IndentationLevel = Math.Min(next.Depth, 4);
        bool real = next.Run != null;
        SelectionStyle = real ? UITableViewCellSelectionStyle.Default : UITableViewCellSelectionStyle.None;
        Accessory = next.Kind switch
        {
            RowKind.Opens or RowKind.Pick when real => UITableViewCellAccessory.DisclosureIndicator,
            RowKind.Tick or RowKind.Choice when next.On => UITableViewCellAccessory.Checkmark,
            _ => UITableViewCellAccessory.None
        };
        if (next.Kind == RowKind.Switch)
        {
            if (flip == null) { flip = new(); flip.ValueChanged += (_, _) => row?.Run?.Invoke(); }
            if (flip.On != next.On) flip.SetState(next.On, Window != null);
            AccessoryView = flip;
        }
        else AccessoryView = null;

        AccessibilityLabel = next.Text;
        AccessibilityTraits = (next.Kind == RowKind.Text || !real ? UIAccessibilityTrait.StaticText : UIAccessibilityTrait.Button)
            | (next.Kind == RowKind.Choice && next.On ? UIAccessibilityTrait.Selected : UIAccessibilityTrait.None);
        AccessibilityHint = (next.Kind switch { RowKind.Pick when real => "Opens its page", RowKind.Switch or RowKind.Tick => "Double tap to change", _ => null })!;
    }

    // Answered here, because iOS would give the switch's own value for the whole line, and that is 1 or 0.
    [Export("accessibilityValue")]
    public string? Said
    {
        get => row?.Kind switch { RowKind.Switch => row.On ? "On" : "Off", RowKind.Tick => row.On ? "Ticked" : "Not ticked", _ => null };
        [Export("setAccessibilityValue:")]
        set { }
    }

    // Asked for when VoiceOver comes here, so they always fit what is true now.
    [Export("accessibilityCustomActions")]
    public UIAccessibilityCustomAction[]? Actions
    {
        get => row?.Actions?.Invoke().Select(action => new UIAccessibilityCustomAction(action.Text, new Func<UIAccessibilityCustomAction, bool>(_ => { action.Run(); return true; }))).ToArray();
        [Export("setAccessibilityCustomActions:")]
        set { }
    }
}

/// <summary>One page: a list, a button to stop the preview, and a line at the bottom that VoiceOver says when it changes.</summary>
internal abstract class Screen : UIViewController, IUITableViewDataSource, IUITableViewDelegate
{
    // Beyond this, a list is simply shown again.
    private const int MostSteps = 200;
    private readonly UILabel line = new() { Lines = 0, Font = UIFont.PreferredBody!, AdjustsFontForContentSizeCategory = true, TextAlignment = UITextAlignment.Center, Hidden = true };
    private readonly UIButton stop = UIButton.FromType(UIButtonType.System);
    private IReadOnlyList<Part> parts = [];
    private bool listening;

    protected Screen(Services app, string title)
    {
        App = app;
        Title = title;
        List = new(CGRect.Empty, UITableViewStyle.InsetGrouped) { TranslatesAutoresizingMaskIntoConstraints = false };
    }

    internal Services App { get; }
    internal UITableView List { get; }
    internal IReadOnlyList<Part> Parts => parts;
    internal string Line => line.Text ?? "";
    internal UIButton StopButton => stop;
    protected bool OnScreen { get; private set; }

    /// <summary>What the page says now.</summary>
    protected abstract IReadOnlyList<Part> Build();
    /// <summary>The page is there, or is there again.</summary>
    protected virtual void Came() { }
    /// <summary>The pick this page already has its own stop button for.</summary>
    protected virtual string? HasStop => null;
    /// <summary>What is saved has changed.</summary>
    internal virtual void Reload() => Refresh();

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.SystemGroupedBackground;
        List.RegisterClassForCellReuse(typeof(RowCell), RowCell.Name);
        List.RegisterClassForHeaderFooterViewReuse(typeof(UITableViewHeaderFooterView), "words");
        List.RowHeight = List.SectionHeaderHeight = List.SectionFooterHeight = UITableView.AutomaticDimension;
        List.EstimatedRowHeight = 52;
        List.EstimatedSectionHeaderHeight = List.EstimatedSectionFooterHeight = 40;
        List.KeyboardDismissMode = UIScrollViewKeyboardDismissMode.OnDrag;
        stop.SetTitle("Stop preview", UIControlState.Normal);
        stop.TitleLabel!.Font = UIFont.PreferredHeadline!;
        stop.TitleLabel.AdjustsFontForContentSizeCategory = true;
        stop.TouchUpInside += (_, _) => App.Previews.Stop();
        stop.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
        stop.Hidden = true;
        var foot = new UIStackView([stop, line]) { Axis = UILayoutConstraintAxis.Vertical, Spacing = 4, TranslatesAutoresizingMaskIntoConstraints = false };
        View.AddSubviews(List, foot);
        var room = View.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            List.TopAnchor.ConstraintEqualTo(View.TopAnchor), List.LeadingAnchor.ConstraintEqualTo(View.LeadingAnchor), List.TrailingAnchor.ConstraintEqualTo(View.TrailingAnchor),
            List.BottomAnchor.ConstraintEqualTo(foot.TopAnchor), foot.LeadingAnchor.ConstraintEqualTo(room.LeadingAnchor, 16), foot.TrailingAnchor.ConstraintEqualTo(room.TrailingAnchor, -16),
            foot.BottomAnchor.ConstraintEqualTo(View.KeyboardLayoutGuide.TopAnchor)]);
        parts = Build();
        List.DataSource = this;
        List.Delegate = this;
    }

    public override void ViewWillAppear(bool animated) { base.ViewWillAppear(animated); Listen(true); Refresh(); }
    public override void ViewDidAppear(bool animated) { base.ViewDidAppear(animated); OnScreen = true; Came(); }
    public override void ViewWillDisappear(bool animated)
    {
        OnScreen = false;
        base.ViewWillDisappear(animated);
        // A message is old news when someone comes back to this tab.
        if (NavigationController is { } way && way.TabBarController is { } tabs && tabs.SelectedViewController != way) Write("");
    }
    public override void ViewDidDisappear(bool animated) { Listen(false); base.ViewDidDisappear(animated); }

    private void Listen(bool on)
    {
        if (on == listening) return;
        listening = on;
        if (on) { App.Learned += Learned; App.Previews.Changed += Playing; App.Previews.Failed += Broken; Playing(); }
        else { App.Learned -= Learned; App.Previews.Changed -= Playing; App.Previews.Failed -= Broken; }
    }

    private void Learned(string? warning) { Refresh(); if (warning != null && OnScreen) Say(warning); }
    private void Broken() { if (OnScreen) Say("This preview could not be played."); }

    private void Playing()
    {
        // The sound stops when the screen goes off, which is far sooner than a whole song ends.
        UIApplication.SharedApplication.IdleTimerDisabled = App.Previews.Whole;
        bool hide = App.Previews.Id == null || App.Previews.Id == HasStop;
        if (stop.Hidden != hide) stop.Hidden = hide;
        if (App.Previews.Id == null && (Line.StartsWith("Playing ", StringComparison.Ordinal) || ShareText.IsLooking(Line))) Write("");
        Refresh();
    }

    // ---- The list ----

    /// <summary>Changes only what is different, so VoiceOver stays where it is.</summary>
    internal void Refresh()
    {
        if (!IsViewLoaded || List.DataSource == null) return;
        var before = parts;
        var next = Build();
        if (List.Window == null || before.Count != next.Count || Steps(before, next) is not { } steps) { parts = next; List.ReloadData(); return; }
        if (steps.Gone.Count + steps.New.Count > 0)
        {
            List.PerformBatchUpdates(() =>
            {
                parts = next;
                List.DeleteRows([.. steps.Gone], UITableViewRowAnimation.None);
                List.InsertRows([.. steps.New], UITableViewRowAnimation.None);
            }, null!);
        }
        parts = next;
        bool taller = false;
        // Also those just outside the screen, which iOS keeps ready.
        var changed = Changed(before, next);
        if (changed.Length > 0) List.ReconfigureRows(changed);
        for (int at = 0; at < next.Count; at++)
        {
            if (before[at].Title != next[at].Title) taller |= Words(List.GetHeaderView(at), next[at].Title, true);
            if (before[at].Foot != next[at].Foot) taller |= Words(List.GetFooterView(at), next[at].Foot, false);
        }
        if (taller) UIView.PerformWithoutAnimation(() => { List.BeginUpdates(); List.EndUpdates(); });
    }

    private static NSIndexPath[] Changed(IReadOnlyList<Part> before, IReadOnlyList<Part> next) => [.. next.Index().SelectMany(part =>
    {
        var was = before[part.Index].Rows.ToDictionary(row => row.Key);
        return part.Item.Rows.Index().Where(row => was.TryGetValue(row.Item.Key, out var old) && (old.Text, old.On, old.Kind, old.Run == null) != (row.Item.Text, row.Item.On, row.Item.Kind, row.Item.Run == null))
            .Select(row => NSIndexPath.FromRowSection(row.Index, part.Index));
    })];

    /// <returns>Null when the order changed or too much is different.</returns>
    private static (List<NSIndexPath> Gone, List<NSIndexPath> New)? Steps(IReadOnlyList<Part> before, IReadOnlyList<Part> next)
    {
        List<NSIndexPath> gone = [], fresh = [];
        for (int part = 0; part < next.Count; part++)
        {
            string[] was = [.. before[part].Rows.Select(row => row.Key)], now = [.. next[part].Rows.Select(row => row.Key)];
            HashSet<string> had = [.. was], has = [.. now];
            // The same line twice cannot be told apart.
            if (had.Count != was.Length || has.Count != now.Length || !was.Where(has.Contains).SequenceEqual(now.Where(had.Contains))) return null;
            gone.AddRange(was.Index().Where(row => !has.Contains(row.Item)).Select(row => NSIndexPath.FromRowSection(row.Index, part)));
            fresh.AddRange(now.Index().Where(row => !had.Contains(row.Item)).Select(row => NSIndexPath.FromRowSection(row.Index, part)));
            if (gone.Count + fresh.Count > MostSteps) return null;
        }
        return (gone, fresh);
    }

    private Row? At(NSIndexPath at) => at.Section < parts.Count && at.Row < parts[at.Section].Rows.Count ? parts[at.Section].Rows[at.Row] : null;

    [Export("numberOfSectionsInTableView:")]
    public nint NumberOfSections(UITableView tableView) => parts.Count;
    public nint RowsInSection(UITableView tableView, nint section) => parts[(int)section].Rows.Count;

    public UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        var cell = (RowCell)tableView.DequeueReusableCell(RowCell.Name, indexPath);
        if (At(indexPath) is { } row) cell.Show(row);
        return cell;
    }

    [Export("tableView:viewForHeaderInSection:")]
    public UIView GetViewForHeader(UITableView tableView, nint section) => Around(parts[(int)section].Title, true)!;
    [Export("tableView:viewForFooterInSection:")]
    public UIView GetViewForFooter(UITableView tableView, nint section) => Around(parts[(int)section].Foot, false)!;

    private UIView? Around(string text, bool head)
    {
        if (text == "") return null;
        var view = List.DequeueReusableHeaderFooterView("words");
        Words(view, text, head);
        return view;
    }

    private static bool Words(UITableViewHeaderFooterView? view, string text, bool head)
    {
        if (view == null) return false;
        var look = OperatingSystem.IsIOSVersionAtLeast(18) ? head ? UIListContentConfiguration.HeaderConfiguration : UIListContentConfiguration.FooterConfiguration
            : head ? UIListContentConfiguration.PlainHeaderConfiguration : UIListContentConfiguration.GroupedFooterConfiguration;
        look.Text = text;
        look.TextProperties.NumberOfLines = 0;
        // Apple's grey is too pale for some people.
        look.TextProperties.Color = UIColor.Label;
        view.ContentConfiguration = look;
        view.IsAccessibilityElement = true;
        view.AccessibilityLabel = text;
        view.AccessibilityTraits = head ? UIAccessibilityTrait.Header : UIAccessibilityTrait.StaticText;
        return true;
    }

    [Export("tableView:didSelectRowAtIndexPath:")]
    public void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, true);
        At(indexPath)?.Run?.Invoke();
    }

    /// <summary>Takes VoiceOver to a line that just came in place of another.</summary>
    internal void Focus(int part, int row)
    {
        if (part >= parts.Count || row >= parts[part].Rows.Count) return;
        var at = NSIndexPath.FromRowSection(row, part);
        List.ScrollToRow(at, UITableViewScrollPosition.None, false);
        List.LayoutIfNeeded();
        Voice.Go(List.CellAt(at));
    }

    // ---- Messages ----

    /// <summary>Puts a message on the line at the bottom, and has VoiceOver say it.</summary>
    internal void Say(string text)
    {
        Write(text);
        if (text != "") App.Speak(text);
    }

    /// <summary>The same without speech, which would talk over the music.</summary>
    internal void Write(string text)
    {
        line.Text = text;
        if (line.Hidden != (text == "")) line.Hidden = text == "";
    }

    /// <summary>Two fingers, twice: stops the preview from anywhere.</summary>
    public override bool AccessibilityPerformMagicTap()
    {
        if (App.Previews.Id == null) return Magic();
        App.Previews.Stop();
        return true;
    }

    protected virtual bool Magic() => false;

    // ---- Boxes ----

    /// <summary>False while something else is open in front of this page.</summary>
    internal bool InFront => OnScreen && PresentedViewController == null && NavigationController?.PresentedViewController == null && TabBarController?.PresentedViewController == null;

    internal void Tell(string title, string text) => Box(title, text, "OK");

    /// <param name="no">What the other button says, if there is one.</param>
    internal void Box(string title, string text, string yes, Action? run = null, string? no = null)
    {
        var box = UIAlertController.Create(title, text.ReplaceLineEndings("\n"), UIAlertControllerStyle.Alert);
        if (no != null) box.AddAction(UIAlertAction.Create(no, UIAlertActionStyle.Cancel, null));
        var ok = UIAlertAction.Create(yes, UIAlertActionStyle.Default, _ => run?.Invoke());
        box.AddAction(ok);
        box.PreferredAction = ok;
        Show(box);
    }

    /// <summary>Puts something in front of whatever is there now.</summary>
    internal void Show(UIViewController next)
    {
        UIViewController from = NavigationController?.TabBarController ?? (UIViewController?)NavigationController ?? this;
        while (from.PresentedViewController is { IsBeingDismissed: false } above) from = above;
        from.PresentViewController(next, true, null);
    }

    internal void Choose(string title, IReadOnlyList<(string Text, Action Run)> options) => Show(new UINavigationController(new ChooseScreen(App, title, options)));

    internal async Task<bool> Browse(Uri address)
    {
        try { return await App.OpenAddress(address); }
        catch (Exception) { return false; }
    }

    internal bool Save(Action save)
    {
        if (Services.Try(save) is not { } trouble) return true;
        Tell("Not saved", trouble);
        return false;
    }

    internal void Push(Screen next) => NavigationController?.PushViewController(next, true);

    /// <summary>The shared words mark keys for Windows with an ampersand.</summary>
    internal static string Plain(string text) => text.Replace("&", "");
}

/// <summary>A page that came up over another one, with Cancel at the top. The scrub gesture also closes it.</summary>
internal abstract class Sheet : Screen
{
    protected Sheet(Services app, string title) : base(app, title) =>
        NavigationItem.LeftBarButtonItem = new(UIBarButtonSystemItem.Cancel, (_, _) => Close(null));

    protected void Done(string text, Action run) => NavigationItem.RightBarButtonItem = new(text, UIBarButtonItemStyle.Done, (_, _) => run());

    /// <param name="then">Done once this is gone, because it may bring up something of its own.</param>
    protected void Close(Action? then)
    {
        if (PresentingViewController is { } under) under.DismissViewController(true, () => then?.Invoke()); else then?.Invoke();
    }

    public override bool AccessibilityPerformEscape() { Close(null); return true; }
}

internal sealed class ChooseScreen(Services app, string title, IReadOnlyList<(string Text, Action Run)> options) : Sheet(app, title)
{
    protected override IReadOnlyList<Part> Build() => [new("", [.. options.Select((option, at) => new Row(at.ToString(), option.Text, RowKind.Button, () => Close(option.Run)))])];
}

/// <summary>A few switches and one button.</summary>
internal sealed class SwitchScreen : Sheet
{
    private readonly string[] texts;
    private readonly bool[] on;
    private readonly (string Text, Action Run)? other;

    internal SwitchScreen(Services app, string title, string[] texts, bool[] on, string ok, Action<bool[]> done, (string Text, Action Run)? other) : base(app, title)
    {
        (this.texts, this.on, this.other) = (texts, on, other);
        Done(ok, () => Close(() => done(on)));
    }

    protected override IReadOnlyList<Part> Build()
    {
        Part all = new("", [.. texts.Select((text, at) => new Row(at.ToString(), text, RowKind.Switch, () => { on[at] = !on[at]; Refresh(); }, on[at]))]);
        return other is { } more ? [all, new("", [new("other", more.Text, RowKind.Button, () => Close(more.Run))])] : [all];
    }
}

/// <summary>A page of text. Each part under its own heading is quicker to move through than one long text.</summary>
internal sealed class TextScreen(Services app, string title, string text) : Screen(app, title)
{
    protected override IReadOnlyList<Part> Build()
    {
        var all = new List<(string Title, List<Row> Rows)>();
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n').Where(line => line.Trim() != ""))
        {
            if (line.EndsWith(':')) { all.Add((line, [])); continue; }
            if (all.Count == 0) all.Add(("", []));
            all[^1].Rows.Add(new($"{all.Count} {all[^1].Rows.Count}", line));
        }
        return [.. all.Select(part => new Part(part.Title, part.Rows))];
    }
}

/// <summary>Asks for one or two lines of text.</summary>
internal sealed class WriteScreen : UIViewController, IUITextViewDelegate
{
    private readonly string? above;
    private readonly IReadOnlyList<(string Label, string Now, int Most)> fields;
    private readonly Action<string[]> done;
    private readonly List<UITextView> boxes = [];

    internal WriteScreen(string title, string? above, IReadOnlyList<(string Label, string Now, int Most)> fields, string ok, Action<string[]> done)
    {
        Title = title;
        (this.above, this.fields, this.done) = (above, fields, done);
        NavigationItem.LeftBarButtonItem = new(UIBarButtonSystemItem.Cancel, (_, _) => Leave());
        NavigationItem.RightBarButtonItem = new(ok, UIBarButtonItemStyle.Done, (_, _) => Finish());
    }

    internal IReadOnlyList<UITextView> Boxes => boxes;

    internal void Finish()
    {
        string[] texts = [.. boxes.Select(box => (box.Text ?? "").Trim())];
        DismissViewController(true, () => done(texts));
    }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.SystemGroupedBackground;
        var column = new UIStackView { Axis = UILayoutConstraintAxis.Vertical, Spacing = 12, TranslatesAutoresizingMaskIntoConstraints = false };
        if (above != null) column.AddArrangedSubview(Words(above));
        foreach (var (label, now, _) in fields)
        {
            var words = Words(label);
            // The box says its own name.
            words.IsAccessibilityElement = false;
            column.AddArrangedSubview(words);
            var box = new UITextView { Text = now, Font = UIFont.PreferredBody!, AdjustsFontForContentSizeCategory = true, ScrollEnabled = false, BackgroundColor = UIColor.SecondarySystemGroupedBackground, AccessibilityLabel = label, Delegate = this };
            box.Layer.CornerRadius = 10;
            box.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
            boxes.Add(box);
            column.AddArrangedSubview(box);
        }
        var scroll = new UIScrollView { TranslatesAutoresizingMaskIntoConstraints = false };
        scroll.AddSubview(column);
        View.AddSubview(scroll);
        var room = View.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            scroll.TopAnchor.ConstraintEqualTo(room.TopAnchor), scroll.LeadingAnchor.ConstraintEqualTo(room.LeadingAnchor), scroll.TrailingAnchor.ConstraintEqualTo(room.TrailingAnchor), scroll.BottomAnchor.ConstraintEqualTo(View.KeyboardLayoutGuide.TopAnchor),
            column.TopAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TopAnchor, 16), column.BottomAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.BottomAnchor, -16),
            column.LeadingAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.LeadingAnchor, 16), column.TrailingAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.TrailingAnchor, -16)]);
    }

    private static UILabel Words(string text) => new() { Text = text.ReplaceLineEndings("\n"), Lines = 0, Font = UIFont.PreferredBody!, AdjustsFontForContentSizeCategory = true };

    /// <summary>Holds each box to its length. Of a long paste, what fits is kept.</summary>
    [Export("textView:shouldChangeTextInRange:replacementText:")]
    public bool ShouldChangeText(UITextView textView, NSRange range, string text)
    {
        int most = fields[boxes.IndexOf(textView)].Most, room = most - ((textView.Text ?? "").Length - (int)range.Length);
        if (text.Length <= room) return true;
        // Never half of a letter that takes two places, such as an emoji.
        if (room > 0 && char.IsHighSurrogate(text[room - 1])) room--;
        if (room > 0 && textView.SelectedTextRange is { } place) textView.ReplaceText(place, text[..room]);
        Voice.Say($"The rest does not fit. This holds {most} letters.");
        Edited(textView);
        return false;
    }

    /// <summary>What was written is not lost by a swipe.</summary>
    [Export("textViewDidChange:")]
    public void Edited(UITextView textView) => ModalInPresentation = Written;

    internal bool Written => boxes.Index().Any(box => (box.Item.Text ?? "") != fields[box.Index].Now);

    private void Leave()
    {
        if (!Written) { DismissViewController(true, null); return; }
        var ask = UIAlertController.Create("Leave without saving?", "What you wrote here will be lost.", UIAlertControllerStyle.Alert);
        ask.AddAction(UIAlertAction.Create("Keep writing", UIAlertActionStyle.Cancel, null));
        ask.AddAction(UIAlertAction.Create("Leave", UIAlertActionStyle.Destructive, _ => DismissViewController(true, null)));
        PresentViewController(ask, true, null);
    }

    public override bool AccessibilityPerformEscape() { Leave(); return true; }
}

/// <summary>Asks for a time of day.</summary>
internal sealed class TimeScreen : UIViewController
{
    private readonly UIDatePicker picker = new() { Mode = UIDatePickerMode.Time, PreferredDatePickerStyle = UIDatePickerStyle.Wheels, TranslatesAutoresizingMaskIntoConstraints = false };

    internal TimeScreen(string title, TimeOnly now, Action<TimeOnly> done)
    {
        Title = title;
        Picker = picker;
        var calendar = NSCalendar.CurrentCalendar;
        picker.Date = calendar.DateFromComponents(new NSDateComponents { Year = 2026, Month = 1, Day = 1, Hour = now.Hour, Minute = now.Minute });
        NavigationItem.LeftBarButtonItem = new(UIBarButtonSystemItem.Cancel, (_, _) => DismissViewController(true, null));
        NavigationItem.RightBarButtonItem = new(UIBarButtonSystemItem.Done, (_, _) =>
        {
            var set = calendar.Components(NSCalendarUnit.Hour | NSCalendarUnit.Minute, picker.Date);
            DismissViewController(true, () => done(new((int)set.Hour, (int)set.Minute)));
        });
    }

    internal UIDatePicker Picker { get; }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.SystemBackground;
        View.AddSubview(picker);
        picker.TopAnchor.ConstraintEqualTo(View.SafeAreaLayoutGuide.TopAnchor, 16).Active = true;
        picker.CenterXAnchor.ConstraintEqualTo(View.CenterXAnchor).Active = true;
    }

    public override bool AccessibilityPerformEscape() { DismissViewController(true, null); return true; }
}
