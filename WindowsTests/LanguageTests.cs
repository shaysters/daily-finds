namespace DailyFinds;

public class LanguageTests
{
    private static readonly Language Polish = Language.Read("Language: polski\nCode: pl\nTranslator: Kewin Wysocki\nEN: Choose your language\nPL: Wybierz język\nEN: Cancel\nPL: Anuluj");

    [Fact]
    public void TheQuestionIsInTheComputersLanguageAndInEnglish() => Sta.Run(() =>
    {
        using var dialog = new LanguageDialog([Language.English, Polish], Polish);
        Assert.Equal("Wybierz język / Choose your language", dialog.Rows.AccessibleName);
        Assert.Equal(["English", "polski"], dialog.Rows.Items.Cast<string>());
        Assert.Equal("pl", dialog.Chosen.Code);
        dialog.Rows.SelectedIndex = 0;
        Assert.Equal("en", dialog.Chosen.Code);
    });

    [Fact]
    public void InEnglishItIsAskedOnce() => Sta.Run(() =>
    {
        using var dialog = new LanguageDialog([Language.English, Polish], Language.English);
        Assert.Equal("Choose your language", dialog.Rows.AccessibleName);
        Assert.Equal("en", dialog.Chosen.Code);
    });

    [Fact]
    public void SettingsKeepsAChangedLanguageForTheNextStart() => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Form.Languages = [Language.English, Polish];
        desk.Form.ChooseLanguage(Language.English);
        Assert.Null(Languages.Chosen(desk.Library.Folder, desk.Form.Languages));
        desk.Form.ChooseLanguage(Polish);
        Assert.Equal("pl", Languages.Chosen(desk.Library.Folder, desk.Form.Languages)!.Code);
        Assert.Contains("next time Daily Finds starts", desk.Form.Status.Text);
        Assert.Equal("en", Words.Now.Code);
    });

    [Fact]
    public void ATextWindowHasANamedCloseButton() => Sta.Run(() =>
    {
        using var dialog = new TextDialog("Title", "Text");
        Assert.Equal("Close", ((Button)dialog.CancelButton!).Text);
    });
}
