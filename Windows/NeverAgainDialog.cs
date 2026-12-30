namespace DailyFinds;

/// <summary>Asks how far a block should go. Nothing wider is blocked unless its box is ticked.</summary>
internal sealed class NeverAgainDialog : ChoiceDialog
{
    internal static string CollaborationText => SettingsText.Collaborations;
    internal static string SubgenreText => SettingsText.Subgenres;
    internal static string ListedText => SettingsText.ListedUnder;

    private readonly Pick pick;
    internal RadioButton? Item { get; }
    internal RadioButton? Artist { get; }
    internal RadioButton? Genre { get; }
    internal CheckBox Collaborations { get; } = Ui.Check(CollaborationText);
    internal CheckBox Subgenres { get; } = Ui.Check(SubgenreText);
    internal CheckBox Listed { get; } = Ui.Check(ListedText);

    internal NeverAgainDialog(Pick pick) : base(Words.Of("Never again"), new(560, 300))
    {
        this.pick = pick;
        if (pick.Kind != PickKind.Artist)
            Item = Radio(pick.Kind == PickKind.Song ? Words.Of("Just this song: {name}", Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)) : Words.Of("Just this album: {name}", Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)));
        if (pick.ArtistIds.Count > 0) Artist = Radio(Words.Of("This artist: {name}", pick.MainArtist ?? pick.ArtistName));
        if (pick.GenreId != "") Genre = Radio(Words.Of("This genre: {name}", pick.GenreName));
        (Item ?? Artist ?? Genre)!.Checked = true;
        var choices = new[] { Item, Artist, Collaborations, (Control?)Genre, Subgenres, Listed }.OfType<Control>().ToArray();
        foreach (var box in new[] { Collaborations, Subgenres, Listed }) box.Margin = new(24, 3, 3, 3);
        foreach (var radio in choices.OfType<RadioButton>()) radio.CheckedChanged += (_, _) => Fit();
        AccessibleDescription = Words.Of("This starts with your next new picks. Today's picks stay as they are.");
        Fill(Ui.Column(Ui.Group(Words.Of("What should never come up again?"), choices), Ui.Label(AccessibleDescription)));
        Fit();
    }

    internal Block? Result { get; private set; }

    // Names can contain "&", which must not become a menu key.
    private static RadioButton Radio(string text) => new() { Text = text, AutoSize = true, UseMnemonic = false };

    private void Fit()
    {
        Collaborations.Visible = Collaborations.Enabled = Artist?.Checked == true;
        Subgenres.Visible = Subgenres.Enabled = Listed.Visible = Listed.Enabled = Genre?.Checked == true;
    }

    internal Block Chosen() => Genre?.Checked == true ? new(BlockTarget.Genre, pick.GenreId, pick.GenreName, Subgenres.Checked, Listed.Checked)
        : Artist?.Checked == true ? new(BlockTarget.Artist, pick.ArtistIds[0], pick.MainArtist ?? pick.ArtistName, Collaborations.Checked)
        : new(pick.Kind == PickKind.Song ? BlockTarget.Song : BlockTarget.Album, pick.Id, Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName));

    protected override bool Accept() { Result = Chosen(); return true; }
}
