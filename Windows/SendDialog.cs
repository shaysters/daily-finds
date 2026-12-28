namespace DailyFinds;

/// <summary>What goes with a find sent to a friend.</summary>
internal sealed class SendDialog : ChoiceDialog
{
    internal TextBox Note { get; } = new() { AccessibleName = "Message to your friend, optional", MaxLength = FindMessage.MaxNote };
    internal TextBox From { get; } = new() { AccessibleName = "Your name, optional", MaxLength = FindMessage.MaxName };

    internal SendDialog(string name, string note, string from) : base("Send to a friend", new(520, 260))
    {
        Note.Text = note.Length > FindMessage.MaxNote ? note[..FindMessage.MaxNote] : note;
        From.Text = from;
        Ok.Text = "Copy message";
        AccessibleDescription = name;
        var label = new Label { Text = name, AutoSize = true, UseMnemonic = false };
        Fill(Ui.Column(label, Ui.Label("&Message to your friend, optional:"), Note, Ui.Label("Your &name, optional:"), From,
            Ui.Label("This copies one message to paste into a text, email or chat. Anyone can read it. If your friend has the app, they can add it to their finds.")));
        Note.Width = From.Width = 460;
        Shown += (_, _) => Note.Focus();
    }
}
