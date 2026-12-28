namespace DailyFinds;

/// <summary>A long list to tick: search it, or go through one family or region at a time. Space ticks the selected row.</summary>
internal sealed class TickPage
{
    private readonly TickModel model;
    private readonly ListStore store = new(typeof(bool), typeof(string));
    private readonly SearchEntry search;
    private readonly ComboBoxText group;
    private readonly Label total = Ui.Label("");
    private bool filling;
    private IReadOnlyList<TickRow> rows = [];

    internal Box View { get; }
    internal TreeView List { get; }
    internal Action<string> Speak = Ui.Announce;

    internal TickPage(string many, string label, TickModel model)
    {
        this.model = model;
        string title = char.ToUpperInvariant(many[0]) + many[1..];
        search = Ui.Named(new SearchEntry { PlaceholderText = "Search " + many, WidthChars = 30 }, "Search " + many);
        search.Changed += (_, _) => { if (!filling) Show(); };
        search.Activated += (_, _) => { if (search.Text != "" && rows.Count > 0) List!.GrabFocus(); };
        var choice = Ui.Choice(label, [.. model.Groups.Select(name => (name, model.GroupText(name)))], model.Groups[0], _ => { if (filling) return; filling = true; search.Text = ""; filling = false; Show(); }, out group);
        List = Ui.Named(new TreeView(store) { HeadersVisible = false, EnableSearch = false }, title);
        var tick = new CellRendererToggle { Activatable = true };
        tick.Toggled += (_, args) => Toggle(int.Parse(args.Path, System.Globalization.CultureInfo.InvariantCulture));
        List.AppendColumn("", tick, "active", 0);
        List.AppendColumn("", new CellRendererText { Ypad = 4 }, "text", 1);
        List.Selection.Mode = SelectionMode.Browse;
        List.KeyPressEvent += Pressed;
        var list = Ui.Scroll(List, 200);
        View = Ui.Column(search, choice, list,
            Ui.Row(Ui.Button("Tick T&hese", () => SetShown(true)), Ui.Button("U&ntick These", () => SetShown(false)), Ui.Button("&Tick All " + title, () => SetAll(true)), Ui.Button("&Untick All " + title, () => SetAll(false))), total);
        Ui.Grow(View, list);
        Show();

        [GLib.ConnectBefore]
        void Pressed(object sender, KeyPressEventArgs args)
        {
            if (!Ui.Plain(args.Event) || args.Event.Key is not (Gdk.Key.space or Gdk.Key.KP_Space)) return;
            if (Row >= 0) Toggle(Row);
            args.RetVal = true;
        }
    }

    internal IReadOnlyList<TickRow> Shown => rows;
    internal SearchEntry SearchField => search;
    internal string Total => total.Text;
    internal int Row => List.Selection.GetSelected(out var at) ? store.GetPath(at).Indices[0] : -1;
    private string Group => model.Groups[Math.Max(0, group.Active)];

    internal void Search(string text) => search.Text = text;

    private void Show()
    {
        rows = string.IsNullOrWhiteSpace(search.Text) ? model.In(Group) : model.Search(search.Text);
        store.Clear();
        foreach (var row in rows) store.AppendValues(model.Ticked(row.Item.Id), Name(row));
        if (rows.Count > 0) { using var top = new TreePath([0]); List.SetCursor(top, null, false); List.ScrollToCell(top, null, false, 0, 0); }
        Count();
    }

    private void Count()
    {
        total.Text = model.TotalText + (string.IsNullOrWhiteSpace(search.Text) ? "" : $". {rows.Count} found");
        for (int at = 0; at < model.Groups.Count; at++)
            if (group.Model.IterNthChild(out var place, at) && model.GroupText(model.Groups[at]) is var text && (string)group.Model.GetValue(place, 0) != text) ((ListStore)group.Model).SetValue(place, 0, text);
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
        for (int row = 0; row < rows.Count; row++)
            if (store.IterNthChild(out var at, row) && (bool)store.GetValue(at, 0) != model.Ticked(rows[row].Item.Id)) store.SetValue(at, 0, model.Ticked(rows[row].Item.Id));
        Count();
    }
}
