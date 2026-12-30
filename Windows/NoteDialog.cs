namespace DailyFinds;

internal sealed class NoteDialog : ChoiceDialog
{
    internal TextBox Note { get; } = new() { AccessibleName = Words.Of("Note, optional"), MaxLength = 2000 };

    internal NoteDialog(string name, string note) : base(note == "" ? Words.Of("Save to Finds") : Words.Of("Edit note"), new(480, 170))
    {
        MinimumSize = new(420, 170);
        Note.Text = note;
        Ok.Text = Words.Of("Save");
        var label = new Label { Text = name, AutoSize = true, UseMnemonic = false };
        AccessibleDescription = name;
        Fill(Ui.Stack(Note, label, Ui.Label(Words.Of("Note, optional:")), Note));
        Shown += (_, _) => Note.Focus();
    }
}
