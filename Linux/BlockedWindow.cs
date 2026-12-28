namespace DailyFinds;

/// <summary>Everything from "Never again", to change or undo.</summary>
internal sealed class BlockedWindow
{
    private readonly Library library;
    private readonly ListStore store = new(typeof(string));
    private readonly CheckButton wider, listed;
    private readonly Button remove;
    private readonly Box view;
    private bool filling;
    internal TreeView List { get; }

    internal BlockedWindow(Library library)
    {
        this.library = library;
        wider = Ui.Check("", false, on => Change(block => block with { Wider = on }));
        listed = Ui.Check(SettingsText.ListedUnder, false, on => Change(block => block with { ListedUnder = on }));
        // They come and go with what is selected.
        wider.NoShowAll = listed.NoShowAll = true;
        remove = Ui.Button("&Remove", Remove);
        List = Ui.Named(new TreeView(store) { HeadersVisible = false, EnableSearch = false }, "Never again");
        List.AppendColumn("", new CellRendererText { Ypad = 4 }, "text", 0);
        List.Selection.Mode = SelectionMode.Browse;
        List.Selection.Changed += (_, _) => { if (!filling) ShowSelected(); };
        List.KeyPressEvent += Pressed;
        var list = Ui.Scroll(List, 220);
        view = Ui.Column(list, wider, listed, Ui.Row(remove));
        Ui.Grow(view, list);
        Reload(0);

        [GLib.ConnectBefore]
        void Pressed(object sender, KeyPressEventArgs args)
        {
            if (!Ui.Plain(args.Event) || args.Event.Key is not (Gdk.Key.Delete or Gdk.Key.KP_Delete)) return;
            Remove();
            args.RetVal = true;
        }
    }

    internal void Run()
    {
        using var box = new Dialog { Title = "Never again", TransientFor = Ui.Front, Modal = true };
        box.SetDefaultSize(560, 400);
        ((Box)box.ContentArea).PackStart(view, true, true, 0);
        Ui.Run(box, "&Close", null, List);
    }

    private int Row => List.Selection.GetSelected(out var at) ? store.GetPath(at).Indices[0] : -1;
    private Block? Selected => Row is >= 0 and var row && row < library.Blocks.Count ? library.Blocks[row] : null;
    internal int Rows => store.IterNChildren();

    private void Reload(int select)
    {
        filling = true;
        store.Clear();
        foreach (var block in library.Blocks) store.AppendValues(block.Text);
        // With nothing blocked, one row says so.
        if (library.Blocks.Count == 0) store.AppendValues("Nothing is here yet.");
        filling = false;
        using var path = new TreePath([Math.Clamp(select, 0, Math.Max(0, library.Blocks.Count - 1))]);
        List.SetCursor(path, null, false);
        ShowSelected();
    }

    private void ShowSelected()
    {
        filling = true;
        var block = Selected;
        wider.Visible = block?.Target is BlockTarget.Artist or BlockTarget.Genre;
        wider.Label = Ui.Keyed(block?.Target == BlockTarget.Genre ? SettingsText.Subgenres : SettingsText.Collaborations);
        wider.Active = block?.Wider == true;
        listed.Visible = block?.Target == BlockTarget.Genre;
        listed.Active = block?.ListedUnder == true;
        remove.Sensitive = block != null;
        filling = false;
    }

    private void Save(IEnumerable<Block> next)
    {
        if (Services.Try(() => library.SaveBlocks(next)) is { } trouble) Ui.Show("Not saved", trouble);
    }

    private void Change(Func<Block, Block> change)
    {
        if (filling || Selected is not { } block) return;
        int row = Row;
        Save(library.Blocks.Select(other => other == block ? change(other) : other));
        if (row < library.Blocks.Count && store.IterNthChild(out var at, row)) store.SetValue(at, 0, library.Blocks[row].Text);
        ShowSelected();
    }

    internal void Remove()
    {
        if (Selected is not { } block) return;
        int row = Row;
        Save(library.Blocks.Where(other => other != block));
        Reload(row);
        List.GrabFocus();
    }
}
