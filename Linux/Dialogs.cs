namespace DailyFinds;

/// <summary>The small boxes that ask something.</summary>
internal static class Dialogs
{
    private static Entry Field(string text) => new() { Text = text, WidthChars = 50, ActivatesDefault = true };
    private static Label For(string text, Widget field) => new(Ui.Keyed(text)) { Xalign = 0, UseUnderline = true, MnemonicWidget = field };
    private static string Cut(string text, int most) => text.Trim() is var all && all.Length > most ? all[..most] : all;

    internal static string? Note(string name, string note)
    {
        var field = Field(note);
        return Ui.Ask("Save to Finds", name, "&Save", "&Cancel", Ui.Column(For("&Note, optional:", field), field), field) ? field.Text.Trim() : null;
    }

    internal static (string Note, string From)? Send(string name, string note, string from)
    {
        Entry message = Field(note), sender = Field(from);
        return Ui.Ask("Send to a friend", name + "\n\nThis copies one message to paste into a text, email or chat. Anyone can read it. If your friend has the app, they can add it to their finds.", "C&opy Message", "&Cancel",
            Ui.Column(For("&Message to your friend, optional:", message), message, For("Your &name, optional:", sender), sender), message)
            ? (Cut(message.Text, FindMessage.MaxNote), Cut(sender.Text, FindMessage.MaxName)) : null;
    }

    /// <summary>Asks whether closing the window closes the app.</summary>
    internal static (OnClose Answer, bool Remember)? Closing()
    {
        var remember = Ui.Check(DailyFinds.Closing.Remember, false);
        return Ui.Ask3(DailyFinds.Closing.Question, DailyFinds.Closing.About, DailyFinds.Closing.Quit, DailyFinds.Closing.Keep, "&Cancel", remember) is { } quit ? (quit ? OnClose.Quit : OnClose.KeepRunning, remember.Active) : null;
    }

    /// <summary>Asks how far a block should go. Nothing wider is blocked unless its box is ticked.</summary>
    internal static Block? Never(Pick pick)
    {
        var form = new NeverForm(pick);
        return Ui.Ask("What should never come up again?", "This starts with your next new picks. Today's picks stay as they are.", "&Never Again", "&Cancel", form.View, form.What) ? form.Chosen : null;
    }

    internal sealed class NeverForm
    {
        private readonly Pick pick;
        private BlockTarget target;
        internal ComboBoxText What { get; }
        internal CheckButton Collaborations { get; } = Ui.Check(SettingsText.Collaborations, false);
        internal CheckButton Subgenres { get; } = Ui.Check(SettingsText.Subgenres, false);
        internal CheckButton Listed { get; } = Ui.Check(SettingsText.ListedUnder, false);
        internal Box View { get; }

        internal NeverForm(Pick pick)
        {
            this.pick = pick;
            var options = new List<(BlockTarget, string)>();
            if (pick.Kind != PickKind.Artist) options.Add((pick.Kind == PickKind.Song ? BlockTarget.Song : BlockTarget.Album, $"Just this {pick.Kind.ToString().ToLowerInvariant()}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}"));
            if (pick.ArtistIds.Count > 0) options.Add((BlockTarget.Artist, "This artist: " + (pick.MainArtist ?? pick.ArtistName)));
            if (pick.GenreId != "") options.Add((BlockTarget.Genre, "This genre: " + pick.GenreName));
            target = options[0].Item1;
            // A name can have an ampersand of its own.
            options = [.. options.Select(row => (row.Item1, row.Item2.Replace("&", "&&")))];
            var row = Ui.Choice("Never &again", options, target, next => { target = next; Fit(); }, out var what);
            What = what;
            View = Ui.Column(row, Collaborations, Subgenres, Listed);
            Fit();
        }

        private void Fit()
        {
            Collaborations.Sensitive = target == BlockTarget.Artist;
            Subgenres.Sensitive = Listed.Sensitive = target == BlockTarget.Genre;
        }

        internal Block Chosen => target switch
        {
            BlockTarget.Genre => new(target, pick.GenreId, pick.GenreName, Subgenres.Active, Listed.Active),
            BlockTarget.Artist => new(target, pick.ArtistIds[0], pick.MainArtist ?? pick.ArtistName, Collaborations.Active),
            _ => new(target, pick.Id, Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName))
        };
    }
}
