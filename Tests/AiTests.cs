using System.Net;
using System.Text.Json.Nodes;

namespace DailyFinds;

public sealed class AiTests : IDisposable
{
    private const string Id = "b539e453-c4fe-47e3-8a07-8517eac74429";
    private static readonly GenreCatalogue Genres = new([new("g1", "dream pop", "Rock", [], 100, null)]);
    private readonly TempFolder folder = new();
    private readonly FastClock clock = new();
    public void Dispose() => folder.Dispose();
    private static AiLevel Read(string json) => AiMusic.Read(JsonNode.Parse(json)!);

    // Real descriptions from MusicBrainz.
    [Theory]
    [InlineData("AI artist")]
    [InlineData("Ai Artist")]
    [InlineData("ai generated music")]
    [InlineData("AI")]
    [InlineData("A.I Black Metal")]
    [InlineData("AI‐generated blues music")]
    [InlineData("Swiss AI-generated Viking metal project")]
    [InlineData("fictional japanese jazz fusion using AI")]
    [InlineData("AI rap music project by Raffaele Annunziata")]
    [InlineData("AI impersonation")]
    [InlineData("Japanese AI singer-songwriter")]
    [InlineData("Uzbek AI music")]
    [InlineData("Brazilian AI phonk producer")]
    public void ADescriptionCanSayAnArtistIsAi(string comment) => Assert.Equal(AiLevel.Artist, AiMusic.Described(comment));

    [Theory]
    [InlineData("AI project?")]
    [InlineData("AI? music")]
    [InlineData("Likely AI slop")]
    [InlineData("Presumably AI generated artist")]
    [InlineData("ambient/psychill, possibly AI-generated")]
    public void AnUnsureDescriptionOnlySaysPossibly(string comment) => Assert.Equal(AiLevel.Possibly, AiMusic.Described(comment));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ai Kawashima")]
    [InlineData("Ai Nishida")]
    [InlineData("Japanese duo with Ai")]
    [InlineData("has song \"Ai, Ai, Ai\"")]
    [InlineData("Oni Ai")]
    [InlineData("CeVIO AI")]
    [InlineData("Synthesizer V AI")]
    [InlineData("AI resercher")]
    [InlineData("AI illustrator")]
    [InlineData("American rapper and AI company founder from Las Vegas")]
    [InlineData("human band, not the AI artist")]
    [InlineData("pianist, no AI music")]
    [InlineData("Samurai band")]
    public void PeopleAndSingingSoftwareAreNotCalledAi(string? comment) => Assert.Equal(AiLevel.None, AiMusic.Described(comment));

    [Fact]
    public void OneVoteIsNotEnoughAndOldArtistsNeverGoByVotes()
    {
        Assert.Equal(AiLevel.None, Read("""{"tags":[{"name":"ai","count":1},{"name":"ai generated","count":1}]}"""));
        Assert.Equal(AiLevel.None, Read("""{"tags":[{"name":"ai cover art","count":5},{"name":"ai aso","count":5}]}"""));
        Assert.Equal(AiLevel.Possibly, Read("""{"tags":[{"name":"ai-generated","count":2}]}"""));
        Assert.Equal(AiLevel.None, Read("""{"life-span":{"begin":"1984-05"},"tags":[{"name":"ai slop","count":4}]}"""));
        Assert.Equal(AiLevel.Artist, Read("""{"disambiguation":"AI artist","tags":[{"name":"ai","count":1}]}"""));
    }

    [Fact]
    public void TheListGoesByExactArtistPages()
    {
        // The Velvet Sundown is only thought to be AI there, Xania Monet uses it.
        var rows = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(typeof(AiMusic).Assembly.GetManifestResourceStream("DailyFinds.AiArtists.json")!)!;
        string Page(int level, string site) => rows.First(row => row.Value == level && row.Key.StartsWith(site)).Key[(site.Length + 1)..];
        Assert.Equal(AiLevel.Possibly, AiMusic.Listed(["https://open.spotify.com/artist/" + Page(1, "spotify")]));
        Assert.Equal(AiLevel.Uses, AiMusic.Listed([null, "https://music.apple.com/us/artist/some-name/" + Page(2, "apple") + "?uo=4"]));
        Assert.Equal(AiLevel.Artist, AiMusic.Listed(["https://open.spotify.com/artist/" + Page(1, "spotify"), "https://open.spotify.com/artist/" + Page(3, "spotify") + "/"]));
        Assert.Equal(AiLevel.None, AiMusic.Listed(["https://open.spotify.com/artist/0000000000000000000000", "https://open.spotify.com/album/" + Page(1, "spotify"), "https://example.com/artist/" + Page(1, "spotify"), "nonsense"]));
        Assert.Equal(AiLevel.Uses, Read($$$"""{"relations":[{"type":"free streaming","url":{"resource":"https://open.spotify.com/artist/{{{Page(2, "spotify")}}}"} }]}"""));
    }

    [Fact]
    public async Task WhatIsFoundIsKeptAndABusyServiceNeverStopsPicks()
    {
        var library = new Library(folder.Path);
        var web = new FakeWeb().Text("ws/2/artist/", """{"name":"X","disambiguation":"AI artist"}""");
        Assert.Equal(AiLevel.Artist, await new ArtistGuide(new Http(web, clock), library, clock).Ai(Id, default));
        Assert.Contains(web.Asked, address => address.Contains("tags"));
        Assert.Equal(AiLevel.Artist, new Library(folder.Path).Pages(Id)!.Ai);
        var busy = new FakeWeb().Text("musicbrainz.org", "", HttpStatusCode.ServiceUnavailable);
        Assert.Equal(AiLevel.None, await new ArtistGuide(new Http(busy, clock), new Library(folder.Path + "2"), clock).Ai(Id, default));
    }

    [Fact]
    public async Task ArtistsSavedBeforeThisAreCheckedAgainButStillWorkWhenBusy()
    {
        var library = new Library(folder.Path);
        library.SavePages(new(Id, ["Old"], [], new(2026, 12, 27)));
        var busy = new FakeWeb().Text("musicbrainz.org", "", HttpStatusCode.ServiceUnavailable);
        Assert.Equal(["Old"], (await new ArtistGuide(new Http(busy, clock), library, clock).More(Id, default))!.Names);
        var web = new FakeWeb().Text("ws/2/artist/", """{"name":"X","disambiguation":"AI artist"}""");
        Assert.Equal(AiLevel.Artist, (await new ArtistGuide(new Http(web, clock), library, clock).More(Id, default))!.Ai);
    }

    private static Task<PickResult> Pick(Choices choices, Func<string, AiLevel> level, int year = 2025, PickKind kind = PickKind.Song)
    {
        var music = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item("one", year), FakeMusic.Item("two", year)],
            Album = id => new(AlbumCheck.Good, "Album " + id, "Artist " + id, [new("artist-" + id, "Artist " + id, null)], year, []) };
        return new Picker(music, Genres, new Random(1), null, (id, _) => Task.FromResult(level(id))).Pick(new(new(2026, 12, 27), [kind], choices, [], [], false), default);
    }

    [Fact]
    public async Task AiArtistsAreMarkedOrLeftOutAsChosen()
    {
        static AiLevel Level(string id) => id == "artist-one" ? AiLevel.Possibly : AiLevel.None;
        Assert.Equal(AiLevel.Possibly, Assert.Single((await Pick(Choices.Default, _ => AiLevel.Possibly)).Picks).Ai);
        foreach (var kind in Enum.GetValues<PickKind>())
            Assert.Equal(["artist-two"], Assert.Single((await Pick(Choices.Default with { Ai = AiChoice.LeaveOut }, Level, kind: kind)).Picks).ArtistIds);
        // Music from before such tools existed is not AI, whatever a list says about the name.
        Assert.Equal(AiLevel.None, Assert.Single((await Pick(Choices.Default, _ => AiLevel.Artist, 1991)).Picks).Ai);
    }

    [Fact]
    public async Task AnAiAlbumFromThisDateIsLeftOutToo()
    {
        var music = new FakeMusic { OfDay = _ => [new("a", "Album", "Artist", 2025)], Album = id => new(AlbumCheck.Good, "Album", "Artist", [new("x", "Artist", null)], 2025, []) };
        var ask = new PickRequest(new(2026, 12, 27), [], Choices.Default, [], [], false);
        var picker = new Picker(music, Genres, new Random(1), null, (_, _) => Task.FromResult(AiLevel.Artist));
        Assert.Equal(AiLevel.Artist, (await picker.OnThisDay(ask, default)).Album!.Ai);
        Assert.Null((await picker.OnThisDay(ask with { Choices = Choices.Default with { Ai = AiChoice.LeaveOut } }, default)).Album);
    }

    [Fact]
    public void TheWarningComesBeforeTheName()
    {
        Assert.Equal("Song, possibly AI: Title by Artist, 1991, dream pop", ShareText.Row(Sample.Pick(), ai: AiLevel.Possibly));
        Assert.Equal("Song, artist uses AI: Title by Artist, 1991, dream pop", ShareText.Row(Sample.Pick(), ai: AiLevel.Uses));
        Assert.Equal("On this day, AI artist: Title by Artist, 1991, dream pop", ShareText.Row(Sample.Pick(PickKind.Album), "On this day", AiLevel.Artist));
        Assert.StartsWith("AI artist: Name", ShareText.Row(Sample.Pick(PickKind.Artist, title: "Name", artist: "Name"), ai: AiLevel.Artist));
        Assert.Contains("can be wrong", ShareText.Details(Sample.Pick(), AiLevel.Possibly));
        Assert.DoesNotContain("AI", ShareText.Details(Sample.Pick()));
    }

    [Fact]
    public void APickGetsWhatWasLearnedLater()
    {
        var library = new Library(folder.Path);
        var pick = Sample.Pick(artistIds: ["other", Id], year: 2025);
        Assert.Equal(AiLevel.None, AiMusic.Of(pick, library));
        library.SavePages(new(Id, [], [], new(2026, 12, 27), AiLevel.Uses));
        Assert.Equal(AiLevel.Uses, AiMusic.Of(pick, library));
        Assert.Equal(AiLevel.Artist, AiMusic.Of(pick with { Ai = AiLevel.Artist }, library));
        Assert.Equal(AiLevel.None, AiMusic.Of(pick with { Year = 1991 }, library));
    }

    [Fact]
    public void ChangingTheChoicePreparesTomorrowAgain()
    {
        var library = new Library(folder.Path);
        var days = new DayService(library, new Picker(new FakeMusic(), Genres, new Random(1)), Genres, clock);
        string before = days.Fingerprint();
        library.SaveChoices(library.Choices with { Ai = AiChoice.LeaveOut });
        Assert.NotEqual(before, days.Fingerprint());
    }
}
