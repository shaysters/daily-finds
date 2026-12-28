namespace DailyFinds;

/// <summary>A list of picks, the details of the selected one, and its buttons. Enter plays or stops the preview, Delete removes a find.</summary>
internal sealed class PickPage
{
    private readonly ListStore rows = new(typeof(string));
    private readonly TextView details;
    private readonly Func<Pick, string?> about;
    private bool filling;

    internal PickPage(string title, Func<Pick, string?> about, Action<Pick> reading, Action play, Action stop, Menu menu, Widget? above, IEnumerable<Button> buttons, Action? remove = null)
    {
        this.about = about;
        Title = title;
        List = Ui.Named(new TreeView(rows) { HeadersVisible = false, EnableSearch = false }, title);
        List.AppendColumn("", new CellRendererText { Ypad = 4 }, "text", 0);
        List.Selection.Mode = SelectionMode.Browse;
        List.Selection.Changed += (_, _) => { if (filling) return; ShowDetails(); if (Selected?.Pick is { } pick) reading(pick); };
        List.RowActivated += (_, _) => { if (!held) play(); };
        List.KeyPressEvent += Pressed;
        List.KeyReleaseEvent += (_, _) => held = false;
        List.PopupMenu += (_, args) => { menu.ShowAll(); menu.PopupAtWidget(List, Gdk.Gravity.Center, Gdk.Gravity.NorthWest, null); menu.SelectFirst(false); args.RetVal = true; };
        List.ButtonPressEvent += Clicked;
        menu.AttachToWidget(List, null);
        Scroll = Ui.Scroll(List, 140);
        var text = Ui.Reading("Details", out details);
        Button[] all = [.. buttons];
        Play = all[0];
        View = above == null ? Ui.Column(Scroll, text) : Ui.Column(above, Scroll, text);
        Ui.Grow(View, Scroll);
        // More than one row, so that they also fit a narrow window.
        foreach (var group in all.Chunk(5)) View.PackStart(Ui.Row(group), false, false, 0);

        [GLib.ConnectBefore]
        void Pressed(object sender, KeyPressEventArgs args)
        {
            if (!Ui.Plain(args.Event)) return;
            // A key that is held down would start and stop the preview over and over.
            if (Ui.Enter(args.Event)) { if (!held) { held = true; play(); } args.RetVal = true; }
            else if (args.Event.Key is Gdk.Key.Delete or Gdk.Key.KP_Delete && remove != null) { remove(); args.RetVal = true; }
            else if (args.Event.Key == Gdk.Key.Escape) { stop(); args.RetVal = true; }
        }

        [GLib.ConnectBefore]
        void Clicked(object sender, ButtonPressEventArgs args)
        {
            if (args.Event.Button != 3 || !List.GetPathAtPos((int)args.Event.X, (int)args.Event.Y, out var path)) return;
            Select(path.Indices[0]);
            menu.ShowAll();
            menu.PopupAtPointer(args.Event);
            args.RetVal = true;
        }
    }

    private bool held;
    internal string Title { get; }
    internal Box View { get; }
    internal TreeView List { get; }
    internal ScrolledWindow Scroll { get; }
    internal Button Play { get; }
    internal string Details => details.Buffer.Text;
    internal IReadOnlyList<PickEntry> Entries { get; private set; } = [];
    internal int Row => List.Selection.GetSelected(out var at) ? rows.GetPath(at).Indices[0] : -1;
    internal PickEntry? Selected => Row is >= 0 and var row && row < Entries.Count ? Entries[row] : null;

    /// <summary>Lines that changed are rewritten where they are, so reading and focus are never interrupted.</summary>
    internal void Show(IReadOnlyList<PickEntry> next, bool startAtTop = false)
    {
        var before = Entries;
        var at = Selected;
        int kept = Row;
        Entries = next;
        if (!startAtTop && next.Count == before.Count)
        {
            for (int row = 0; row < next.Count; row++)
                if (next[row].Text != before[row].Text && rows.IterNthChild(out var place, row)) rows.SetValue(place, 0, next[row].Text);
        }
        else
        {
            filling = true;
            rows.Clear();
            foreach (var entry in next) rows.AppendValues(entry.Text);
            filling = false;
            // New rows go on top, so the row is found by what it is. Its number only counts once it is gone.
            int same = startAtTop || at?.Pick is not { } pick ? -1 : next.ToList().FindIndex(row => row.Pick is { } other && other.Kind == pick.Kind && other.Id == pick.Id && row.Date == at.Date && row.OnThisDay == at.OnThisDay);
            if (next.Count > 0) Select(startAtTop ? 0 : same >= 0 ? same : Math.Clamp(kept, 0, next.Count - 1));
        }
        ShowDetails();
    }

    internal void Select(int row)
    {
        using var path = new TreePath([row]);
        List.SetCursor(path, null, false);
        List.ScrollToCell(path, null, false, 0, 0);
    }

    internal void ShowDetails()
    {
        var row = Selected;
        string text = row?.Details ?? "", before = Details;
        if (row?.Pick is { } pick) text = PickLists.Whole(text, about(pick));
        text = text.ReplaceLineEndings("\n");
        if (before == text) return;
        // More about the same pick is added at the end, which does not move someone who is already reading.
        if (before != "" && text.StartsWith(before, StringComparison.Ordinal)) { var end = details.Buffer.EndIter; int place = details.Buffer.CursorPosition; details.Buffer.Insert(ref end, text[before.Length..]); details.Buffer.PlaceCursor(details.Buffer.GetIterAtOffset(place)); return; }
        details.Buffer.Text = text;
        details.Buffer.PlaceCursor(details.Buffer.StartIter);
    }
}
