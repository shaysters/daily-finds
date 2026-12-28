namespace DailyFinds;

/// <summary>One line of a list. Pick is null while that row is still empty.</summary>
internal sealed record PickEntry(string Text, DateOnly Date, Pick? Pick, bool OnThisDay = false, Find? Find = null, string Details = "");

internal sealed class PickList : AppearanceList
{
    internal PickList(string name)
    {
        AccessibleName = name;
        View = View.Details;
        HeaderStyle = ColumnHeaderStyle.None;
        MultiSelect = false;
        FullRowSelect = true;
        HideSelection = false;
        Columns.Add("Pick", 700);
    }

    internal event Action? Play;
    internal event Action? Removed;
    internal PickEntry? Selected => SelectedItems.Count == 1 ? (PickEntry)SelectedItems[0].Tag! : null;
    internal IEnumerable<PickEntry> Entries => Items.Cast<ListViewItem>().Select(item => (PickEntry)item.Tag!);

    /// <summary>Lines that changed are rewritten where they are, so reading and focus are never interrupted.</summary>
    internal void ShowRows(IReadOnlyList<PickEntry> rows, bool startAtTop = false)
    {
        if (!startAtTop && rows.Count == Items.Count)
        {
            for (int index = 0; index < rows.Count; index++)
            {
                if (Items[index].Text != rows[index].Text) Items[index].Text = rows[index].Text;
                Items[index].Tag = rows[index];
            }
            return;
        }
        int keep = startAtTop || SelectedIndices.Count == 0 ? 0 : SelectedIndices[0];
        // New rows go on top, so the row is found by what it is. Its number only counts once it is gone.
        if (!startAtTop && Selected is { Pick: { } pick } at)
        {
            int same = rows.ToList().FindIndex(row => row.Pick is { } other && other.Kind == pick.Kind && other.Id == pick.Id && row.Date == at.Date && row.OnThisDay == at.OnThisDay);
            if (same >= 0) keep = same;
        }
        BeginUpdate();
        Items.Clear();
        foreach (var row in rows) Items.Add(new ListViewItem(row.Text) { Tag = row });
        EndUpdate();
        if (Items.Count == 0) return;
        var item = Items[Math.Min(keep, Items.Count - 1)];
        item.Selected = item.Focused = true;
        item.EnsureVisible();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Columns.Count > 0) Columns[0].Width = Math.Max(200, ClientSize.Width - 4);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.Enter) { Play?.Invoke(); return true; }
        if (key == Keys.Delete && Removed != null) { Removed(); return true; }
        return base.ProcessCmdKey(ref message, key);
    }

    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); Play?.Invoke(); }
}

/// <summary>A list of picks, the details of the selected one, and its buttons.</summary>
internal sealed class PickPage : TabPage
{
    internal PickList List { get; }
    internal TextBox Details { get; } = new() { AccessibleName = "Details", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 110 };
    internal Button Play { get; }
    private readonly Func<Pick, string?> about;

    internal PickPage(string title, MainForm owner, Control? above, params (string Text, Action Run)[] extra)
    {
        Text = title;
        UseVisualStyleBackColor = true;
        List = new(title);
        Play = Ui.Button(MainForm.PlayText, owner.TogglePreview);
        var buttons = new List<Control>
        {
            Play, Ui.Button("&Open", owner.OpenDefault), Ui.Button(MainForm.FullText, owner.OpenFull), Ui.Button("Suppor&t the artist...", owner.Buy), Ui.Button("&Save to Finds...", owner.SaveFind),
            Ui.Button("&Never again...", owner.NeverAgain), Ui.Button("Sh&are", owner.Share)
        };
        buttons.AddRange(extra.Select(button => Ui.Button(button.Text, button.Run)));
        List.Play += owner.TogglePreview;
        about = owner.AboutText;
        List.SelectedIndexChanged += (_, _) => { ShowDetails(); if (List.Selected?.Pick is { } pick) owner.Reading(pick); };
        Control[] parts = [List, Details, Ui.Row([.. buttons])];
        Controls.Add(Ui.Stack(List, above == null ? parts : [above, .. parts]));
    }

    internal void ShowDetails()
    {
        var row = List.Selected;
        string text = row?.Details ?? "", before = Details.Text;
        if (row?.Pick is { } pick && about(pick) is { } line) text += "\r\n" + line;
        if (before == text) return;
        int at = Details.SelectionStart;
        Details.Text = text;
        // More about the same pick must not move someone who is already reading.
        if (before != "" && text.StartsWith(before, StringComparison.Ordinal)) Details.Select(at, 0);
    }

    internal void ShowRows(IReadOnlyList<PickEntry> rows, bool startAtTop = false)
    {
        List.ShowRows(rows, startAtTop);
        ShowDetails();
    }
}
