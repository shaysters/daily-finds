namespace DailyFinds;

/// <summary>Everything from "Never again", to change or undo.</summary>
internal sealed class BlockedWindow
{
    private readonly Library library;
    private readonly AnswerWindow window = new(new(0, 0, 560, 380)) { Title = "Never again" };
    private readonly NSButton wider, listed, remove;
    internal PickTable Table { get; } = new() { HeaderView = null, AllowsMultipleSelection = false, RowHeight = 24, Style = NSTableViewStyle.FullWidth };

    internal BlockedWindow(Library library)
    {
        this.library = library;
        wider = Ui.Check("", false, on => Change(block => block with { Wider = on }));
        listed = Ui.Check(SettingsText.ListedUnder, false, on => Change(block => block with { ListedUnder = on }));
        remove = Ui.Button("Remove", Remove);
        Table.AddColumn(new NSTableColumn("block") { ResizingMask = NSTableColumnResizing.Autoresizing });
        Table.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.Uniform;
        Ui.Name(Table, "Never again");
        Table.DataSource = new Rows(library);
        Table.Delegate = new Look(this);
        var list = Ui.Scroll(Table);
        var all = Ui.Column(list, wider, listed, Ui.Row(remove, Ui.Button("Close", () => window.PerformClose(null))));
        Ui.Wide(all, list);
        Ui.Fill(window.ContentView!, all);
        window.InitialFirstResponder = Table;
        Table.Removed += Remove;
        Table.Stopped += () => window.PerformClose(null);
        Reload(0);
    }

    internal void Run() { window.Run(); window.Dispose(); }

    private Block? Selected => Table.SelectedRow is >= 0 and var row && row < library.Blocks.Count ? library.Blocks[(int)row] : null;

    private void Reload(int select)
    {
        Table.ReloadData();
        Table.SelectRow(Math.Clamp(select, 0, Math.Max(0, library.Blocks.Count - 1)), false);
        ShowSelected();
    }

    private void ShowSelected()
    {
        var block = Selected;
        wider.Hidden = block?.Target is not (BlockTarget.Artist or BlockTarget.Genre);
        wider.Title = Ui.Plain(block?.Target == BlockTarget.Genre ? SettingsText.Subgenres : SettingsText.Collaborations);
        wider.State = block?.Wider == true ? NSCellStateValue.On : NSCellStateValue.Off;
        listed.Hidden = block?.Target != BlockTarget.Genre;
        listed.State = block?.ListedUnder == true ? NSCellStateValue.On : NSCellStateValue.Off;
        remove.Enabled = block != null;
    }

    private void Save(IEnumerable<Block> next)
    {
        if (Services.Try(() => library.SaveBlocks(next)) is { } trouble) Ui.Show("Not saved", trouble);
    }

    private void Change(Func<Block, Block> change)
    {
        if (Selected is not { } block) return;
        Save(library.Blocks.Select(row => row == block ? change(row) : row));
        Reload((int)Table.SelectedRow);
    }

    internal void Remove()
    {
        if (Selected is not { } block) return;
        Save(library.Blocks.Where(row => row != block));
        Reload((int)Table.SelectedRow);
        window.MakeFirstResponder(Table);
    }

    private sealed class Rows(Library library) : NSTableViewDataSource
    {
        // With nothing blocked, one row says so.
        public override nint GetRowCount(NSTableView tableView) => Math.Max(1, library.Blocks.Count);
    }

    private sealed class Look(BlockedWindow owner) : NSTableViewDelegate
    {
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row) =>
            Ui.Label(row < owner.library.Blocks.Count ? owner.library.Blocks[(int)row].Text : "Nothing is here yet.");
        public override void SelectionDidChange(NSNotification notification) => owner.ShowSelected();
    }
}
