namespace DailyFinds;

/// <summary>The small boxes that ask something.</summary>
internal static class Dialogs
{
    private static NSTextField Field(string name, string text)
    {
        var field = new NSTextField { StringValue = text };
        Ui.Name(field, name);
        field.WidthAnchor.ConstraintEqualTo(380).Active = true;
        return field;
    }

    private static string Cut(string text, int most) => text.Trim() is var all && all.Length > most ? all[..most] : all;

    internal static string? Note(string name, string note)
    {
        var field = Field("Note, optional", note);
        return Ui.Ask(Ui.Box("Save to Finds", name, "Save", "Cancel"), Ui.Column(Ui.Label("Note, optional:"), field), field) ? field.StringValue.Trim() : null;
    }

    internal static (string Note, string From)? Send(string name, string note, string from)
    {
        NSTextField message = Field("Message to your friend, optional", note), sender = Field("Your name, optional", from);
        var box = Ui.Box("Send to a friend", name + "\n\nThis copies one message to paste into a text, email or chat. Anyone can read it. If your friend has the app, they can add it to their finds.", "Copy Message", "Cancel");
        return Ui.Ask(box, Ui.Column(Ui.Label("Message to your friend, optional:"), message, Ui.Label("Your name, optional:"), sender), message)
            ? (Cut(message.StringValue, FindMessage.MaxNote), Cut(sender.StringValue, FindMessage.MaxName)) : null;
    }

    /// <summary>Asks whether closing the window closes the app.</summary>
    internal static (OnClose Answer, bool Remember)? Closing()
    {
        static string Plain(string text) => text.Replace("&", "");
        var box = Ui.Box(DailyFinds.Closing.Question, DailyFinds.Closing.About, Plain(DailyFinds.Closing.Quit), Plain(DailyFinds.Closing.Keep), "Cancel");
        box.ShowsSuppressionButton = true;
        box.SuppressionButton!.Title = Plain(DailyFinds.Closing.Remember);
        nint chosen = box.RunModal();
        Ui.Closed();
        bool remember = box.SuppressionButton.State == NSCellStateValue.On;
        return chosen == (nint)(long)NSAlertButtonReturn.First ? (OnClose.Quit, remember) : chosen == (nint)(long)NSAlertButtonReturn.Second ? (OnClose.KeepRunning, remember) : null;
    }

    /// <summary>Asks how far a block should go. Nothing wider is blocked unless its box is ticked.</summary>
    internal static Block? Never(Pick pick)
    {
        var form = new NeverForm(pick);
        return Ui.Ask(Ui.Box("What should never come up again?", "This starts with your next new picks. Today's picks stay as they are.", "Never Again", "Cancel"), form.View, form.What) ? form.Chosen : null;
    }

    internal sealed class NeverForm
    {
        private readonly Pick pick;
        private BlockTarget target;
        internal NSPopUpButton What { get; }
        internal NSButton Collaborations { get; } = Ui.Check(SettingsText.Collaborations, false);
        internal NSButton Subgenres { get; } = Ui.Check(SettingsText.Subgenres, false);
        internal NSButton Listed { get; } = Ui.Check(SettingsText.ListedUnder, false);
        internal NSStackView View { get; }

        internal NeverForm(Pick pick)
        {
            this.pick = pick;
            var options = new List<(BlockTarget, string)>();
            if (pick.Kind != PickKind.Artist) options.Add((pick.Kind == PickKind.Song ? BlockTarget.Song : BlockTarget.Album, $"Just this {pick.Kind.ToString().ToLowerInvariant()}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}"));
            if (pick.ArtistIds.Count > 0) options.Add((BlockTarget.Artist, "This artist: " + (pick.MainArtist ?? pick.ArtistName)));
            if (pick.GenreId != "") options.Add((BlockTarget.Genre, "This genre: " + pick.GenreName));
            target = options[0].Item1;
            var row = Ui.Choice("Never again", options, target, next => { target = next; Fit(); }, out var what);
            // Names can hold an ampersand of their own.
            for (int at = 0; at < options.Count; at++) what.ItemAtIndex(at)!.Title = options[at].Item2;
            what.WidthAnchor.ConstraintLessThanOrEqualTo(420).Active = true;
            What = what;
            View = Ui.Column(row, Collaborations, Subgenres, Listed);
            Fit();
        }

        private void Fit()
        {
            Collaborations.Enabled = target == BlockTarget.Artist;
            Subgenres.Enabled = Listed.Enabled = target == BlockTarget.Genre;
        }

        internal void Choose(BlockTarget next) { target = next; Fit(); }

        private static bool On(NSButton box) => box.State == NSCellStateValue.On;
        internal Block Chosen => target switch
        {
            BlockTarget.Genre => new(target, pick.GenreId, pick.GenreName, On(Subgenres), On(Listed)),
            BlockTarget.Artist => new(target, pick.ArtistIds[0], pick.MainArtist ?? pick.ArtistName, On(Collaborations)),
            _ => new(target, pick.Id, Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName))
        };
    }
}
