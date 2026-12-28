namespace DailyFinds;

/// <summary>Space ticks the selected row.</summary>
[Register("TickTable")]
internal sealed class TickTable : NSTableView
{
    internal event Action? Toggled;

    public override void KeyDown(NSEvent theEvent)
    {
        if (theEvent.KeyCode == 49) { if (!theEvent.IsARepeat) Toggled?.Invoke(); }
        else base.KeyDown(theEvent);
    }
}

/// <summary>A long list to tick: search it, or go through one family or region at a time.</summary>
internal sealed class TickPage
{
    private readonly string many;
    private readonly TickModel model;
    private readonly NSSearchField search;
    private readonly NSPopUpButton group;
    private readonly NSTextField total = Ui.Label("");
    private readonly NSButton all, none;
    private IReadOnlyList<TickRow> rows = [];

    internal NSStackView View { get; }
    internal TickTable Table { get; } = new() { HeaderView = null, AllowsMultipleSelection = false, RowHeight = 24, Style = NSTableViewStyle.FullWidth };
    internal Action<string> Speak = Ui.Announce;

    internal TickPage(string many, string label, TickModel model)
    {
        this.many = many;
        this.model = model;
        search = new() { PlaceholderString = "Search " + many };
        Ui.Name(search, "Search " + many);
        search.WidthAnchor.ConstraintEqualTo(260).Active = true;
        search.Changed += (_, _) => Show();
        // Without this, Return in the search would press Save.
        search.SendsWholeSearchString = true;
        search.Activated += (_, _) => { Show(); if (search.StringValue != "" && rows.Count > 0) Table.Window?.MakeFirstResponder(Table); };
        var choice = Ui.Choice(label, [.. model.Groups.Select(name => (name, model.GroupText(name)))], model.Groups[0], _ => { search.StringValue = ""; Show(); }, out group);
        Table.AddColumn(new NSTableColumn("tick") { ResizingMask = NSTableColumnResizing.Autoresizing });
        Table.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform;
        Table.DataSource = new Rows(this);
        Table.Delegate = new Look(this);
        Table.Toggled += () => { if (Table.SelectedRow >= 0) Toggle((int)Table.SelectedRow); };
        Ui.Name(Table, char.ToUpperInvariant(many[0]) + many[1..]);
        all = Ui.Button("Tick These", () => SetShown(true));
        none = Ui.Button("Untick These", () => SetShown(false));
        var list = Ui.Scroll(Table);
        View = Ui.Column(search, choice, list, Ui.Row(all, none, Ui.Button("Tick All " + char.ToUpperInvariant(many[0]) + many[1..], () => SetAll(true)), Ui.Button("Untick All " + char.ToUpperInvariant(many[0]) + many[1..], () => SetAll(false))), total);
        Ui.Wide(View, list);
        list.HeightAnchor.ConstraintGreaterThanOrEqualTo(140).Active = true;
        Show();
    }

    internal IReadOnlyList<TickRow> Shown => rows;
    internal NSSearchField SearchField => search;
    internal string Total => total.StringValue;
    private string Group => model.Groups[Math.Max(0, (int)group.IndexOfSelectedItem)];

    internal void Search(string text) { search.StringValue = text; Show(); }

    private void Show()
    {
        rows = string.IsNullOrWhiteSpace(search.StringValue) ? model.In(Group) : model.Search(search.StringValue);
        Table.ReloadData();
        if (rows.Count > 0) { Table.SelectRow(0, false); Table.ScrollRowToVisible(0); }
        Count();
    }

    private void Count()
    {
        total.StringValue = model.TotalText + (string.IsNullOrWhiteSpace(search.StringValue) ? "" : $". {rows.Count} found");
        for (int at = 0; at < model.Groups.Count; at++) group.ItemAtIndex(at)!.Title = model.GroupText(model.Groups[at]);
    }

    internal static string Name(TickRow row) => row.Under == null ? row.Item.Name : $"{row.Item.Name}, under {row.Under}";

    internal void Toggle(int row)
    {
        string id = rows[row].Item.Id;
        model.Set(id, !model.Ticked(id));
        Changed();
        Speak((model.Ticked(id) ? "Ticked. " : "Not ticked. ") + model.TotalText);
    }

    private void SetShown(bool on)
    {
        foreach (var row in rows) model.Set(row.Item.Id, on);
        Changed();
        Speak(model.TotalText);
    }

    private void SetAll(bool on)
    {
        model.SetAll(on);
        Changed();
        Speak(model.TotalText);
    }

    /// <summary>Rewrites the ticks where they are, so the place in the list is kept.</summary>
    private void Changed()
    {
        // The boxes stay the same ones, because VoiceOver may be on one of them. Rows out of view are made when they are needed.
        for (int row = 0; row < rows.Count; row++)
            if (Table.GetView(0, row, false) is NSButton box) box.State = model.Ticked(rows[row].Item.Id) ? NSCellStateValue.On : NSCellStateValue.Off;
        Count();
    }

    private sealed class Rows(TickPage page) : NSTableViewDataSource
    {
        public override nint GetRowCount(NSTableView tableView) => page.rows.Count;
    }

    private sealed class Look(TickPage page) : NSTableViewDelegate
    {
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row)
        {
            var item = page.rows[(int)row];
            // Its row is looked up again when it is pressed, because rows are used again.
            NSButton? box = null;
            box = Ui.Check(Name(item), page.model.Ticked(item.Item.Id), _ => { if (tableView.RowForView(box!) is >= 0 and var at) page.Toggle((int)at); });
            // Names can hold an ampersand of their own.
            box.Title = Name(item);
            box.RefusesFirstResponder = true;
            return box;
        }
    }
}
