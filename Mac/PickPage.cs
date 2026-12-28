namespace DailyFinds;

/// <summary>A list of picks. Return plays or stops the preview, Delete removes a find.</summary>
[Register("PickTable")]
internal sealed class PickTable : NSTableView
{
    private const ushort Return = 36, Enter = 76, Backspace = 51, ForwardDelete = 117, Escape = 53;
    internal event Action? Play;
    internal event Action? Removed;
    internal event Action? Stopped;

    public override void KeyDown(NSEvent theEvent)
    {
        bool plain = (theEvent.ModifierFlags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask | NSEventModifierMask.AlternateKeyMask)) == 0;
        if (plain && theEvent.KeyCode is Return or Enter) { if (!theEvent.IsARepeat) Play?.Invoke(); }
        else if (plain && theEvent.KeyCode is Backspace or ForwardDelete && Removed != null) Removed();
        else if (plain && theEvent.KeyCode == Escape) Stopped?.Invoke();
        else base.KeyDown(theEvent);
    }
}

/// <summary>A window with picks. Escape stops the preview from anywhere in it.</summary>
[Register("PickWindow")]
internal sealed class PickWindow(CGRect size, NSWindowStyle style, Action stop) : NSWindow(size, style, NSBackingStore.Buffered, false)
{
    [Export("cancelOperation:")]
    public void CancelOperation(NSObject? sender) => stop();
}

/// <summary>A list of picks, the details of the selected one, and its buttons.</summary>
internal sealed class PickPage
{
    private readonly Rows rows;
    private readonly NSScrollView scroll;
    private readonly ReadingView details;
    private readonly Func<Pick, string?> about;

    internal PickPage(string title, Func<Pick, string?> about, Action<Pick> reading, Action play, Action stop, NSMenu menu, NSView? above, IEnumerable<NSButton> buttons)
    {
        this.about = about;
        Title = title;
        Table = new() { HeaderView = null, AllowsMultipleSelection = false, AllowsEmptySelection = true, UsesAutomaticRowHeights = true, Style = NSTableViewStyle.FullWidth, Menu = menu };
        Ui.Name(Table, title);
        Table.AddColumn(new NSTableColumn("pick") { ResizingMask = NSTableColumnResizing.Autoresizing });
        Table.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform;
        Table.DataSource = rows = new();
        Table.Delegate = new Look(this, reading);
        Table.Play += play;
        Table.Stopped += stop;
        Table.DoubleClick += (_, _) => { if (Table.ClickedRow >= 0) play(); };
        scroll = Ui.Scroll(Table);
        var text = Ui.Reading("Details", out details);
        NSButton[] all = [.. buttons];
        Play = all[0];
        // Two rows, so that they also fit a narrow window.
        var first = Ui.Row([.. all.Take(5)]);
        List<NSView> parts = [scroll, text, first];
        if (above != null) parts.Insert(0, above);
        if (all.Length > 5) parts.Add(Ui.Row([.. all.Skip(5)]));
        View = Ui.Column([.. parts]);
        Ui.Wide(View, scroll, text);
        scroll.HeightAnchor.ConstraintGreaterThanOrEqualTo(120).Active = true;
        text.HeightAnchor.ConstraintEqualTo(120).Active = true;
    }

    internal string Title { get; }
    internal NSStackView View { get; }
    internal PickTable Table { get; }
    internal NSButton Play { get; }
    internal string Details => details.Value ?? "";
    internal IReadOnlyList<PickEntry> Entries => rows.Entries;
    internal PickEntry? Selected => Table.SelectedRow is >= 0 and var row && row < rows.Entries.Count ? rows.Entries[(int)row] : null;

    /// <summary>Lines that changed are rewritten where they are, so reading and focus are never interrupted.</summary>
    internal void Show(IReadOnlyList<PickEntry> next, bool startAtTop = false)
    {
        var before = rows.Entries;
        var at = Selected;
        nint kept = Table.SelectedRow;
        rows.Entries = next;
        if (!startAtTop && next.Count == before.Count)
        {
            var changed = new NSMutableIndexSet();
            for (int row = 0; row < next.Count; row++) if (next[row].Text != before[row].Text) changed.Add((nuint)row);
            if (changed.Count > 0) Table.ReloadData(changed, NSIndexSet.FromIndex(0));
        }
        else
        {
            Table.ReloadData();
            // New rows go on top, so the row is found by what it is. Its number only counts once it is gone.
            int same = startAtTop || at?.Pick is not { } pick ? -1 : next.ToList().FindIndex(row => row.Pick is { } other && other.Kind == pick.Kind && other.Id == pick.Id && row.Date == at.Date && row.OnThisDay == at.OnThisDay);
            if (next.Count > 0) Select(startAtTop ? 0 : same >= 0 ? same : Math.Clamp((int)kept, 0, next.Count - 1));
        }
        ShowDetails();
    }

    internal void Select(int row)
    {
        Table.SelectRow(row, false);
        Table.ScrollRowToVisible(row);
    }

    internal void ShowDetails()
    {
        var row = Selected;
        string text = row?.Details ?? "", before = Details;
        if (row?.Pick is { } pick) text = PickLists.Whole(text, about(pick));
        text = text.ReplaceLineEndings("\n");
        if (before == text) return;
        var place = details.SelectedRange;
        details.Value = text;
        // More about the same pick must not move someone who is already reading.
        if (before != "" && text.StartsWith(before, StringComparison.Ordinal)) details.SetSelectedRange(place);
        else details.SetSelectedRange(new NSRange(0, 0));
    }

    private sealed class Rows : NSTableViewDataSource
    {
        internal IReadOnlyList<PickEntry> Entries = [];
        public override nint GetRowCount(NSTableView tableView) => Entries.Count;
    }

    private sealed class Look(PickPage page, Action<Pick> reading) : NSTableViewDelegate
    {
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row)
        {
            var label = tableView.MakeView("pick", this) as NSTextField;
            if (label == null)
            {
                label = NSTextField.CreateWrappingLabel("");
                label.Identifier = "pick";
                label.Selectable = false;
                label.Font = NSFont.SystemFontOfSize(14)!;
            }
            label.StringValue = page.rows.Entries[(int)row].Text;
            return label;
        }

        public override void SelectionDidChange(NSNotification notification)
        {
            page.ShowDetails();
            if (page.Selected?.Pick is { } pick) reading(pick);
        }
    }
}
