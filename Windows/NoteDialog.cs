namespace DailyFinds;

internal sealed class NoteDialog : ChoiceDialog
{
    internal TextBox Note { get; } = new() { AccessibleName = "Note, optional", MaxLength = 2000 };

    internal NoteDialog(string name, string note) : base(note == "" ? "Save to Finds" : "Edit note", new(480, 170))
    {
        MinimumSize = new(420, 170);
        Note.Text = note;
        Ok.Text = "Save";
        var label = new Label { Text = name, AutoSize = true, UseMnemonic = false };
        AccessibleDescription = name;
        Fill(Ui.Stack(Note, label, Ui.Label("Note, optional:"), Note));
        Shown += (_, _) => Note.Focus();
    }
}
