using System.Text.Json.Nodes;

namespace DailyFinds;

public class AndroidUpdateTests
{
    private static JsonNode Page(params string[] releases) => JsonNode.Parse($"[{string.Join(',', releases)}]")!;
    private static string Release(string tag, string url = "https://github.com/shaysters/daily-finds/releases/download/x/DailyFinds.apk", string more = "") =>
        $$"""{"tag_name":"{{tag}}","body":"New things","assets":[{"name":"notes.txt","browser_download_url":"https://github.com/a"},{"name":"DailyFinds.apk","browser_download_url":"{{url}}"}]{{more}}}""";

    [Fact]
    public void TheNewestAndroidVersionIsOfferedAndWindowsOnesAreNot()
    {
        var offer = AndroidUpdate.Newest(Page(Release("v2.0.0"), Release("android-v0.9.1"), Release("android-v0.10.0")), new(0, 9, 0));
        Assert.Equal(new(0, 10, 0), offer!.Version);
        Assert.Equal("New things", offer.Notes);
        Assert.EndsWith("DailyFinds.apk", offer.Download.AbsoluteUri);
    }

    [Theory]
    [InlineData("android-v0.9.0", "")]
    [InlineData("android-v0.8.9", "")]
    [InlineData("android-vnext", "")]
    [InlineData("android-v1.0.0", ",\"draft\":true")]
    [InlineData("android-v1.0.0", ",\"prerelease\":true")]
    public void OthersAreLeftAlone(string tag, string more) => Assert.Null(AndroidUpdate.Newest(Page(Release(tag, more: more)), new(0, 9, 0)));

    [Theory]
    [InlineData("https://example.com/shaysters/daily-finds/DailyFinds.apk")]
    [InlineData("http://github.com/shaysters/daily-finds/releases/download/x/DailyFinds.apk")]
    [InlineData("https://github.com/someone/else/releases/download/x/DailyFinds.apk")]
    public void ADownloadFromAnywhereElseIsRefused(string url) => Assert.Null(AndroidUpdate.Newest(Page(Release("android-v1.0.0", url)), new(0, 9, 0)));

    [Fact]
    public void AnEmptyOrStrangeAnswerIsNoUpdate()
    {
        Assert.Null(AndroidUpdate.Newest(null, new(0, 9, 0)));
        Assert.Null(AndroidUpdate.Newest(JsonNode.Parse("{\"message\":\"no\"}"), new(0, 9, 0)));
    }
}
