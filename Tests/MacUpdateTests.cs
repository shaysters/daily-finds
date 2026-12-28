using System.Text.Json.Nodes;

namespace DailyFinds;

public class MacUpdateTests
{
    [Fact]
    public void OnlyMacVersionsAreOfferedOnAMac()
    {
        static string Release(string tag, string file) => $$"""{"tag_name":"{{tag}}","body":"New","assets":[{"browser_download_url":"https://github.com/shaysters/daily-finds/releases/download/{{tag}}/{{file}}"}]}""";
        var page = JsonNode.Parse($"[{Release("v2.0.0", "Windows.zip")},{Release("android-v3.0.0", "a.apk")},{Release("mac-v0.9.1", "Mac.zip")},{Release("mac-v0.9.2", "Mac.apk")}]");
        Assert.Equal(new(0, 9, 1), GitHubOffer.Mac(page, new(0, 9, 0))!.Version);
        Assert.Null(GitHubOffer.Mac(page, new(0, 9, 1)));
        Assert.Equal(new(3, 0, 0), GitHubOffer.Android(page, new(0, 9, 0))!.Version);
    }
}
