namespace DailyFinds;

/// <summary>An artist's best-known songs and albums. The main window does the work, on the row selected here.</summary>
internal sealed class StartDialog : AppearanceForm
{
    private readonly MainForm owner;
    internal PickList List { get; }
    internal Button Play { get; }
    internal TextBox Status { get; } = new() { AccessibleName = Words.Of("Status"), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };

    internal StartDialog(string artist, MainForm owner)
    {
        this.owner = owner;
        Text = Words.Of("Where to start with {name}", artist);
        ClientSize = new(640, 360);
        MinimumSize = new(460, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        List = new(Words.Of("Best-known music"));
        Play = Ui.Button(MainForm.PlayText, owner.TogglePreview);
        var close = new Button { Text = Words.Of("Close"), AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;
        List.Play += owner.TogglePreview;
        List.ShowRows([new(Words.Of("Looking for their best-known music..."), default, null)]);
        Controls.Add(Ui.Stack(List, List, Status, Ui.Row(Play, Ui.Button(Words.Of("&Open"), owner.OpenDefault), Ui.Button(MainForm.FullText, owner.OpenFull), Ui.Button(Words.Of("Suppor&t the artist..."), owner.Buy), Ui.Button(Words.Of("&Save to Finds..."), owner.SaveFind), close)));
        Shown += (_, _) => List.Focus();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        switch (key)
        {
            case Keys.Control | Keys.O: owner.OpenDefault(); return true;
            case Keys.Control | Keys.P: owner.OpenFull(); return true;
            case Keys.Control | Keys.S: owner.SaveFind(); return true;
            case Keys.Control | Keys.U: owner.Buy(); return true;
            case Keys.Escape when owner.StopIfPlaying(): return true;
            default: return base.ProcessCmdKey(ref message, key);
        }
    }
}
