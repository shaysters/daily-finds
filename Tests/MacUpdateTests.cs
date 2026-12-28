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

    [Theory]
    [InlineData("x64", ".deb"), InlineData("arm64", ".deb"), InlineData("x64", ".tar.gz"), InlineData("arm64", ".tar.gz")]
    public void LinuxIsOfferedTheFileForItsProcessorAndSystem(string processor, string ending)
    {
        const string start = "https://github.com/shaysters/daily-finds/releases/download/linux-v1.2.0/DailyFinds-Linux-";
        string files = string.Join(",", ((string[])["arm64-1.2.0.deb", "arm64-1.2.0.tar.gz", "x64-1.2.0.deb", "x64-1.2.0.tar.gz"]).Select(file => $$"""{"browser_download_url":"{{start}}{{file}}"}"""));
        var page = JsonNode.Parse($$"""[{"tag_name":"mac-v2.0.0","assets":[{{files}}]},{"tag_name":"linux-v1.2.0","assets":[{{files}}]}]""");
        Assert.Equal($"{start}{processor}-1.2.0{ending}", GitHubOffer.Linux(page, new(1, 0, 0), processor, ending)!.Download.AbsoluteUri);
        Assert.Null(GitHubOffer.Linux(page, new(1, 2, 0), processor, ending));
    }
}
