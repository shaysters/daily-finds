using System.Text;

namespace DailyFinds;

public class FindMessageTests
{
    private static readonly GenreCatalogue Genres = new([new("g1", "dream pop", "Rock", [], 1, null)]);
    private static readonly CountryCatalogue Countries = new([new("GH", "Ghana", "Africa", ["aka"], 1)]);
    private static readonly Pick Full = Sample.Pick(title: "椎名 \"50%\" _x_ *y*", artist: "Björk & Someone", artistIds: ["a", "b"], isrc: "GB1", links: new() { ["Deezer"] = "https://www.deezer.com/track/1" }) with
        { MainArtist = "Björk", CountryCode = "GH", CountryName = "Ghana", Explicitness = Explicitness.No };

    private static ReceivedFind? Read(string text) => FindMessage.Read(text, Genres, Countries);
    private static string Write(Pick? pick = null, string note = "For the car", string from = "Sam") => FindMessage.Write(pick ?? Full, note, from, Platforms.For("Spotify", pick ?? Full));
    private static string Coded(string json) => $"MusicFind1:{Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=')};";

    [Fact]
    public void AnyoneCanReadTheMessage()
    {
        string[] lines = Write().Split("\r\n");
        Assert.Equal("Sam found this for you with Daily Finds.", lines[0]);
        Assert.StartsWith("Song: 椎名", lines[1]);
        Assert.Equal("Sam says: For the car", lines[2]);
        Assert.StartsWith("https://open.spotify.com/search/", lines[3]);
        Assert.StartsWith("A music find for you, from Daily Finds.", Write(from: ""));
        Assert.DoesNotContain("says", Write(note: ""));
        Assert.InRange(Write(note: new string('n', 300)).Length, 300, 2000);
    }

    [Theory]
    [InlineData(PickKind.Song)]
    [InlineData(PickKind.Artist)]
    [InlineData(PickKind.Album)]
    public void AFindArrivesWhole(PickKind kind)
    {
        var pick = Full with { Kind = kind, StartWith = kind == PickKind.Artist ? "Song" : null };
        var got = Read(Write(pick))!;
        Assert.Equal(("For the car", "Sam"), (got.Note, got.From));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(pick with { Reason = "From Sam.", TagGenreIds = ["g1"] }), System.Text.Json.JsonSerializer.Serialize(got.Pick));
    }

    [Fact]
    public void AMessageSurvivesBeingPassedOn()
    {
        string text = Write();
        int at = text.IndexOf("MusicFind1:", StringComparison.Ordinal);
        string wrapped = string.Join("\r\n> ", (text[..at] + string.Join("\n> ", text[at..].Chunk(40).Select(part => new string(part)))).Split("\r\n"));
        Assert.Equal(Full.Title, Read("Fwd: look!\r\n> " + wrapped + "\r\nSent from my phone")!.Pick.Title);
        // Chat programs treat these as bold or italics.
        Assert.DoesNotContain(text[at..], letter => letter is '_' or '*' or '~' or '`');
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("MusicFind1:")]
    [InlineData("MusicFind1:!!!!;")]
    [InlineData("MusicFind1:aGVsbG8;")]
    public void OtherTextIsNoFind(string text) => Assert.Null(Read(text));

    [Fact]
    public void ACutOffMessageIsNoFind() => Assert.Null(Read(Write()[..^12]));

    [Theory]
    [InlineData("""{"kind":"song","id":"1","title":"","artist":"A"}""")]
    [InlineData("""{"kind":"video","id":"1","title":"T","artist":"A"}""")]
    [InlineData("""{"kind":"song","title":"T","artist":"A"}""")]
    [InlineData("""{"kind":"song","id":{"a":1},"title":"T","artist":"A"}""")]
    [InlineData("""[1,2]""")]
    [InlineData("null")]
    public void HalfAFindIsNoFind(string json) => Assert.Null(Read(Coded(json)));

    [Fact]
    public void NothingUnsafeGetsIn()
    {
        var got = Read(Coded($$"""{"kind":"song","id":"1","title":"T\u202Eevil\r\n\u0007x","artist":"{{new string('a', 5000)}}","year":99999,"genre":"nope","country":"XX","note":"{{new string('n', 9000)}}","from":"{{new string('s', 500)}}","artistIds":[null,5,"ok"],"links":{"Deezer":"https://evil.example/","Spotify":"file:///c:/x.exe","Bandcamp":"https://a.bandcamp.com/track/x"} }"""))!;
        Assert.Equal("Tevil x", got.Pick.Title);
        Assert.True(got.Pick.ArtistName.Length <= 300 && got.Note.Length <= 300 && got.From.Length <= 40);
        Assert.Equal((null, "", "", null), (got.Pick.Year, got.Pick.GenreId, got.Pick.GenreName, got.Pick.CountryCode));
        Assert.Equal(["ok"], got.Pick.ArtistIds);
        Assert.Equal(["Bandcamp"], got.Pick.Links.Keys);
    }

    [Fact]
    public void AFriendIsNamedInAnExport()
    {
        Find[] finds = [new(Sample.Pick(), new(2026, 12, 27), "", "Sam")];
        Assert.Contains("From Sam", FindsExport.Text(finds));
        Assert.EndsWith(",Sam", FindsExport.Csv(finds).TrimEnd());
    }

    [Fact]
    public void FindsSavedBeforeStillOpen()
    {
        using var folder = new TempFolder();
        new Library(folder.Path).SaveFinds([new(Sample.Pick(), new(2026, 12, 27), "n")]);
        File.WriteAllText(folder.File("Finds.json"), File.ReadAllText(folder.File("Finds.json")).Replace(",\"From\":null", ""));
        Assert.Null(Assert.Single(new Library(folder.Path).Finds).From);
    }

    [Theory]
    [InlineData("\\uFFFE")]
    [InlineData("\\uFFFF")]
    [InlineData("\\uFDD0")]
    public void SignsThatAreNoLettersDoNoHarm(string sign)
    {
        var got = Read(Coded($$"""{"kind":"song","id":"x","title":"One{{sign}} Two","artist":"Some{{sign}}one"}"""))!;
        Assert.Equal("onetwo", Names.Key(got.Pick.Title));
        Assert.True(Names.Same(got.Pick.ArtistName, "Someone"));
    }

    [Theory]
    [InlineData("a\uFFFEb")]
    [InlineData("\uFFFE")]
    [InlineData("a\uD800")]
    public void AnyTextCanBeCompared(string text) => Assert.True(Names.Same(text, text));
}
