using System.Text.Json.Nodes;

namespace DailyFinds;

/// <summary>Notifications that are handed to an iPhone ahead of time.</summary>
public sealed class ComingNoticeTests : IDisposable
{
    private readonly TempFolder folder = new();
    public void Dispose() => folder.Dispose();
    private static readonly DateTime Noon = new(2026, 12, 29, 12, 0, 0);

    private Library Made(Func<Choices, Choices>? change = null)
    {
        var library = new Library(folder.Path);
        var choices = Choices.Default with { Notify = true, NewDayAt = new(9, 0) };
        library.SaveChoices(change?.Invoke(choices) ?? choices);
        return library;
    }

    [Fact]
    public void ThePreparedDayIsNamedAndTheOthersAreNot()
    {
        var library = Made();
        library.SavePrepared(new("print", Sample.Day("2026-12-30", Sample.Pick(PickKind.Song, "s", "Blue Song", "Anna"))));
        var coming = DayNotice.Coming(library, Noon, "print");
        Assert.Equal(7, coming.Count);
        Assert.Equal(new DateTime(2026, 12, 30, 9, 0, 0), coming[0].When);
        Assert.Equal("Song: Blue Song by Anna", coming[0].Text);
        Assert.Equal(DayNotice.Waiting, coming[1].Text);
        Assert.Equal(new DateTime(2027, 1, 5, 9, 0, 0), coming[6].When);
        Assert.False(coming[0].Quiet);
    }

    [Theory]
    [InlineData("2026-12-30", "older")]
    [InlineData("2026-12-31", "print")]
    public void PicksThatWillNotBeShownAreNotNamed(string date, string print)
    {
        var library = Made();
        library.SavePrepared(new(print, Sample.Day(date, Sample.Pick())));
        Assert.Equal(DayNotice.Waiting, DayNotice.Coming(library, Noon, "print")[0].Text);
    }

    [Fact]
    public void AnArtistThatTurnedOutToBeAiIsNotNamed()
    {
        var library = Made(choices => choices with { Ai = AiChoice.LeaveOut });
        library.SavePrepared(new("print", Sample.Day("2026-12-30", Sample.Pick(PickKind.Song, "s", "Blue Song", "Anna"), Sample.Pick(PickKind.Artist, "a", "Robo", "Robo") with { Ai = AiLevel.Artist })));
        Assert.Equal("Song: Blue Song by Anna", DayNotice.Coming(library, Noon, "print")[0].Text);
    }

    [Fact]
    public void ADayThatWasSeenAlreadyIsNotNews()
    {
        var library = Made();
        library.AddDay(Sample.Day("2026-12-29", Sample.Pick()));
        Assert.Equal(new DateTime(2026, 12, 30, 9, 0, 0), DayNotice.Coming(library, new(2026, 12, 29, 8, 0, 0), "print")[0].When);
    }

    [Fact]
    public void NightIsQuietAndOffIsNothing()
    {
        Assert.All(DayNotice.Coming(Made(choices => choices with { NewDayAt = TimeOnly.MinValue }), Noon, "print"), one => Assert.True(one.Quiet));
        Assert.Empty(DayNotice.Coming(Made(choices => choices with { Notify = false }), Noon, "print"));
    }

    [Fact]
    public void OnlyIphoneReleasesAreOffered()
    {
        static string Release(string tag, string file) => $$"""{"tag_name":"{{tag}}","body":"New","assets":[{"browser_download_url":"https://github.com/shaysters/daily-finds/releases/download/{{tag}}/{{file}}"}]}""";
        var page = JsonNode.Parse($"[{Release("android-v3.0.0", "a.apk")},{Release("ios-v0.9.1", "a.ipa")},{Release("v2.0.0", "a.ipa")}]");
        Assert.Equal(new(0, 9, 1), GitHubOffer.Ios(page, new(0, 9, 0))!.Version);
        Assert.Null(GitHubOffer.Ios(page, new(0, 9, 1)));
    }
}
