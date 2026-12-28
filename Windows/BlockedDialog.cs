namespace DailyFinds;

/// <summary>Everything from "Never again", to change or undo.</summary>
internal sealed class BlockedDialog : AppearanceForm
{
    private readonly Library library;
    private bool showing;

    internal ListBox Rows { get; } = new() { AccessibleName = "Never again", IntegralHeight = false };
    internal CheckBox Wider { get; } = Ui.Check("");
    internal CheckBox ListedUnder { get; } = Ui.Check(NeverAgainDialog.ListedText);
    internal Button Remove { get; }

    private sealed record Row(Block Block)
    {
        public override string ToString() =>
            $"{Block.Target}: {Block.Name}{(Block.Wider ? Block.Target == BlockTarget.Genre ? ", with subgenres" : ", with collaborations" : "")}{(Block.ListedUnder ? ", and music listed under it" : "")}";
    }

    internal BlockedDialog(Library library)
    {
        this.library = library;
        Text = "Never again";
        ClientSize = new(600, 380);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Remove = Ui.Button("&Remove", RemoveSelected);
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;
        Rows.SelectedIndexChanged += (_, _) => ShowSelected();
        Rows.KeyDown += (_, key) => { if (key.KeyCode == Keys.Delete) RemoveSelected(); };
        Wider.CheckedChanged += (_, _) => Change();
        ListedUnder.CheckedChanged += (_, _) => Change();
        Controls.Add(Ui.Stack(Rows, Rows, Wider, ListedUnder, Ui.Row(Remove, close)));
        Reload(0);
    }

    private void Reload(int select)
    {
        showing = true;
        Rows.Items.Clear();
        foreach (var block in library.Blocks) Rows.Items.Add(new Row(block));
        if (Rows.Items.Count == 0) Rows.Items.Add("Nothing is here yet.");
        Rows.SelectedIndex = Math.Clamp(select, 0, Rows.Items.Count - 1);
        showing = false;
        ShowSelected();
    }

    private void ShowSelected()
    {
        if (showing) return;
        showing = true;
        var block = (Rows.SelectedItem as Row)?.Block;
        Wider.Visible = block?.Target is BlockTarget.Artist or BlockTarget.Genre;
        Wider.Text = block?.Target == BlockTarget.Genre ? NeverAgainDialog.SubgenreText : NeverAgainDialog.CollaborationText;
        Wider.Checked = block?.Wider == true;
        ListedUnder.Visible = block?.Target == BlockTarget.Genre;
        ListedUnder.Checked = block?.ListedUnder == true;
        Remove.Enabled = Rows.SelectedItem is Row;
        showing = false;
    }

    private void Change()
    {
        if (showing || (Rows.SelectedItem as Row)?.Block is not { } block) return;
        int index = Rows.SelectedIndex;
        if (Saving.Try(this, () => library.SaveBlocks(library.Blocks.Select(row => row == block ? row with { Wider = Wider.Checked, ListedUnder = ListedUnder.Checked } : row))))
        {
            // Changing only the text keeps the focus where it is.
            showing = true;
            Rows.Items[index] = new Row(library.Blocks[index]);
            Rows.SelectedIndex = index;
            showing = false;
        }
        ShowSelected();
    }

    internal void RemoveSelected()
    {
        if (Rows.SelectedItem is not Row row) return;
        int index = Rows.SelectedIndex;
        if (Saving.Try(this, () => library.SaveBlocks(library.Blocks.Where(block => block != row.Block)))) Reload(index);
        Rows.Focus();
    }
}

internal static class Saving
{
    /// <summary>Saves, or explains why it could not. Never loses what was there before.</summary>
    /// <summary>For work the user did not just ask for: never opens a box.</summary>
    internal static string? Quietly(Action save)
    {
        try { save(); return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { return "Something could not be saved. " + error.Message; }
    }

    internal static bool Try(IWin32Window? owner, Action save)
    {
        try { save(); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Failed?.Invoke(error.Message);
            if (Failed == null) MessageBox.Show(owner, "This could not be saved.\r\n\r\n" + error.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    /// <summary>Takes the place of the message box, so tests never open one.</summary>
    internal static Action<string>? Failed;
}
