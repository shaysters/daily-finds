namespace DailyFinds;

public class AiWarningTests
{
    private static Pick Song => TempLibrary.Pick(id: "new", title: "Song", artist: "Robot") with { Year = 2025 };
    private static Desk Open(Pick pick, bool find = false)
    {
        var desk = new Desk(desk => { desk.Library.AddDay(Desk.Day(26, pick)); desk.Library.AddDay(Desk.Day(27, pick)); if (find) desk.Library.SaveFinds([new(pick, new(2026, 12, 27), "")]); });
        _ = desk.Form.Today.List.Handle;
        return desk;
    }

    [Fact]
    public void EveryListWarnsBeforeTheName() => Sta.Run(() =>
    {
        using var desk = Open(Song with { Ai = AiLevel.Possibly }, find: true);
        desk.Form.ShowToday(); desk.Form.ShowFinds(); desk.Form.ShowHistory();
        Assert.StartsWith("Song, possibly AI: Song by Robot", desk.Form.Today.List.Items[0].Text);
        Assert.StartsWith("Song, possibly AI: Song by Robot", desk.Form.Finds.List.Items[0].Text);
        Assert.Contains(desk.Form.History.List.Entries, entry => entry.Text.Contains(", Song, possibly AI: Song by Robot"));
        Assert.StartsWith("Possibly AI: ", desk.Form.Today.Details.Text);
    });

    [Fact]
    public void AWarningLearnedLaterIsShownAndSaidOnce() => Sta.Run(() =>
    {
        using var desk = Open(Song);
        var said = new List<string>();
        desk.Form.Speak = said.Add;
        desk.Learned = id => { desk.Library.SavePages(new(id, [], [], new(2026, 12, 27), AiLevel.Artist)); return Task.CompletedTask; };
        desk.Form.ShowToday();
        Assert.StartsWith("Song: Song by Robot", desk.Form.Today.List.Items[0].Text);
        desk.Form.Learn([Song]).GetAwaiter().GetResult();
        Assert.StartsWith("Song, AI artist: Song by Robot", desk.Form.Today.List.Items[0].Text);
        Assert.StartsWith("AI artist: ", desk.Form.Today.Details.Text);
        Assert.Equal("Robot: AI artist.", desk.Form.Status.Text);
        Assert.True(desk.Form.Today.List.Items[0].Selected);
        desk.Form.Status.Text = "";
        desk.Form.Learn([Song]).GetAwaiter().GetResult();
        Assert.Equal("", desk.Form.Status.Text);
    });

    [Fact]
    public void AnotherSelectedPickIsNotTalkedOver() => Sta.Run(() =>
    {
        using var desk = new Desk(desk => desk.Library.AddDay(Desk.Day(27, Song, TempLibrary.Pick(PickKind.Artist, "human", "Person", "Person"))));
        _ = desk.Form.Today.List.Handle;
        desk.Learned = id => { desk.Library.SavePages(new(id, [], [], new(2026, 12, 27), AiLevel.Artist)); return Task.CompletedTask; };
        desk.Form.ShowToday();
        desk.Form.Today.List.Items[1].Selected = true;
        desk.Form.Status.Text = "";
        desk.Form.Learn([Song]).GetAwaiter().GetResult();
        Assert.Contains("AI artist", desk.Form.Today.List.Items[0].Text);
        Assert.Equal("", desk.Form.Status.Text);
    });

    [Fact]
    public void TheChoiceIsInSettings() => Sta.Run(() =>
    {
        using var dialog = new SettingsDialog(Choices.Default, GenreCatalogue.Load(), CountryCatalogue.Load(), true);
        Assert.True(dialog.AiButtons[AiChoice.Warn].Checked);
        dialog.AiButtons[AiChoice.LeaveOut].Checked = true;
        Assert.True(dialog.OnThisDay.Checked);
        dialog.OnThisDay.Checked = false;
        Assert.True(dialog.FreeButtons[FreeChoice.LeaveOut].Checked);
        dialog.FreeButtons[FreeChoice.MixIn].Checked = true;
        Assert.True(dialog.TryAccept());
        Assert.Equal(AiChoice.LeaveOut, dialog.Result.Ai);
        Assert.Equal(FreeChoice.MixIn, dialog.Result.Free);
        Assert.False(dialog.Result.OnThisDay);
        using var again = new SettingsDialog(dialog.Result, GenreCatalogue.Load(), CountryCatalogue.Load(), false);
        Assert.True(again.AiButtons[AiChoice.LeaveOut].Checked);
        var keys = again.Tabs.TabPages[4].Controls.Cast<Control>().SelectMany(Deep).Where(control => control is RadioButton).Select(control => char.ToLower(control.Text[control.Text.IndexOf('&') + 1])).ToArray();
        Assert.Equal(keys.Length, keys.Distinct().Count());
    });

    private static IEnumerable<Control> Deep(Control control) => control.Controls.Cast<Control>().SelectMany(Deep).Prepend(control);
}
