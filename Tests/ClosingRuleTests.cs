namespace DailyFinds;

public class ClosingRuleTests
{
    private static readonly Choices On = Choices.Default with { Notify = true };
    private readonly List<Choices> saved = [];
    private int asked;

    private OnClose? Close(Choices choices, OnClose? answer = null, bool remember = false) =>
        Closing.Decide(choices, () => { asked++; return answer is { } given ? (given, remember) : null; }, saved.Add);

    [Theory]
    [InlineData(OnClose.Ask), InlineData(OnClose.Quit), InlineData(OnClose.KeepRunning)]
    public void WithoutTheNotificationClosingAlwaysCloses(OnClose setting)
    {
        Assert.Equal(OnClose.Quit, Close(Choices.Default with { Closing = setting }));
        Assert.Equal(0, asked);
    }

    [Theory]
    [InlineData(OnClose.Quit), InlineData(OnClose.KeepRunning)]
    public void ASettingIsNotAskedAgain(OnClose setting)
    {
        Assert.Equal(setting, Close(On with { Closing = setting }));
        Assert.Equal(0, asked);
    }

    [Fact]
    public void SomeoneWhoNeverChoseIsAsked()
    {
        Assert.Equal(OnClose.Ask, Choices.Default.Closing);
        Assert.Equal(OnClose.Quit, Close(On, OnClose.Quit));
        Assert.Empty(saved);
        Assert.Equal(OnClose.KeepRunning, Close(On, OnClose.KeepRunning, true));
        Assert.Equal(On with { Closing = OnClose.KeepRunning }, Assert.Single(saved));
        Assert.Equal(2, asked);
    }

    [Fact]
    public void CancelLeavesTheWindowOpen() => Assert.Null(Close(On));

    [Fact]
    public void ChoicesSavedBeforeThisExistedStillAsk()
    {
        using var folder = new TempFolder();
        new Library(folder.Path).SaveChoices(On);
        string file = System.IO.Path.Combine(folder.Path, "Choices.json"), text = File.ReadAllText(file);
        string old = System.Text.RegularExpressions.Regex.Replace(text, ",\\s*\"Closing\":\\s*\"?\\w+\"?", "");
        Assert.NotEqual(text, old);
        File.WriteAllText(file, old);
        var read = new Library(folder.Path);
        Assert.Empty(read.DamagedFiles);
        Assert.True(read.Choices.Notify);
        Assert.Equal(OnClose.Ask, read.Choices.Closing);
    }
}
