using System.Text.Json;

namespace DailyFinds;

public sealed class FreeMusicTests
{
    private static readonly GenreCatalogue Genres = new([new("g1", "dub", "Reggae", [], 100, null), new("g2", "ambient", "Electronic", [], 100, null)]);
    private static readonly FreeRelease Release = new("abc-01", "Deep Water", "Ana", 2009, ["dub", "chill"], "by-nc-sa/4.0");
    private static readonly FreeTrack[] Tracks = [.. Enumerable.Range(1, 5).Select(number => new FreeTrack($"0{number} song.mp3", "Song " + number, "Ana"))];
    private static readonly Choices Only = Choices.Default with { Free = FreeChoice.Only };

    private static FakeMusic Music(FreeRelease? release = null, FreeTrack[]? tracks = null) =>
        new() { Genre = (_, _, _) => [FakeMusic.Item(), FakeMusic.Item()], Free = _ => [release ?? Release], Tracks = _ => tracks ?? Tracks };

    private static Task<PickResult> Pick(FakeMusic music, Choices choices, PickKind kind = PickKind.Song, int seed = 1, params DayPicks[] history) =>
        new Picker(music, Genres, new Random(seed)).Pick(new(new(2026, 12, 28), [kind], choices, [], history, false), default);

    [Fact]
    public async Task FreeMusicIsOnlyUsedWhenAskedFor()
    {
        var music = Music();
        for (int seed = 0; seed < 30; seed++) Assert.Null(Assert.Single((await Pick(music, Choices.Default, seed: seed)).Picks).Free);
        Assert.Equal(0, music.FreeAsked);
    }

    [Fact]
    public async Task MixedInItComesNowAndThen()
    {
        int free = 0;
        for (int seed = 0; seed < 200; seed++) if (Assert.Single((await Pick(Music(), Choices.Default with { Free = FreeChoice.MixIn }, seed: seed)).Picks).Free != null) free++;
        Assert.InRange(free, 25, 85);
    }

    [Theory]
    [InlineData(PickKind.Song, "Song ")]
    [InlineData(PickKind.Album, "Deep Water")]
    [InlineData(PickKind.Artist, "Ana")]
    public async Task AFreePickKnowsWhereItsSoundIs(PickKind kind, string title)
    {
        var pick = Assert.Single((await Pick(Music(), Only, kind)).Picks);
        Assert.StartsWith(title, pick.Title);
        Assert.Equal(("Ana", "g1", kind == PickKind.Artist ? null : 2009), (pick.ArtistName, pick.GenreId, pick.Year));
        Assert.Equal("https://archive.org/details/abc-01", pick.Links["Internet Archive"]);
        Assert.StartsWith("archive:", pick.Id);
        var hit = await new PreviewFinder(new Http(new FakeWeb())).Find(pick, LyricsChoice.Any, default);
        Assert.StartsWith("https://archive.org/download/abc-01/0", hit!.Audio.AbsoluteUri);
        Assert.EndsWith("%20song.mp3", hit.Audio.AbsoluteUri);
        Assert.EndsWith(", the whole song", hit.Title);
        Assert.Equal(pick.Free, JsonSerializer.Deserialize<Pick>(JsonSerializer.Serialize(pick))!.Free);
    }

    [Fact]
    public async Task WhatWasThereBeforeIsNotPickedAgain()
    {
        var first = Assert.Single((await Pick(Music(), Only)).Picks);
        var again = await Pick(Music(), Only, history: new DayPicks(new(2026, 12, 27), false, [PickKind.Song], [first], null, true));
        Assert.Empty(again.Picks);
        Assert.NotNull(again.Problem);
    }

    [Fact]
    public async Task GenreEraAndLyricsChoicesStillCount()
    {
        Assert.Empty((await Pick(Music(), Only with { AllGenres = false, GenreIds = ["g2"] })).Picks);
        Assert.Empty((await Pick(Music(), Only with { Eras = [1990] })).Picks);
        var none = await Pick(Music(), Only with { Lyrics = LyricsChoice.NonExplicitOnly });
        Assert.Empty(none.Picks);
        Assert.Contains("lyrics", none.Problem);
    }

    [Fact]
    public async Task MixedInItNeverGoesAgainstACountryChoice()
    {
        var music = Music();
        for (int seed = 0; seed < 30; seed++) await Pick(music, Choices.Default with { Free = FreeChoice.MixIn, AllCountries = false, CountryCodes = ["GH"] }, seed: seed);
        Assert.Equal(0, music.FreeAsked);
    }

    [Fact]
    public async Task AiIsLeftOutHereToo()
    {
        var release = Release with { Year = 2025, Tags = ["dub", "AI-generated"] };
        Assert.Equal(AiLevel.Possibly, Assert.Single((await Pick(Music(release), Only)).Picks).Ai);
        Assert.Empty((await Pick(Music(release), Only with { Ai = AiChoice.LeaveOut })).Picks);
    }

    [Fact]
    public async Task AnAlbumNeedsAFewSongsAndABusyArchiveDoesNotStopTheRest()
    {
        Assert.Empty((await Pick(Music(tracks: Tracks[..2]), Only, PickKind.Album)).Picks);
        var busy = Music();
        busy.Free = _ => throw new SourceException("busy");
        for (int seed = 0; seed < 30; seed++) Assert.Single((await Pick(busy, Choices.Default with { Free = FreeChoice.MixIn }, seed: seed)).Picks);
        Assert.Equal(Picker.CannotReach, (await Pick(busy, Only)).Problem);
    }

    [Theory]
    [InlineData("http://creativecommons.org/licenses/by-nc-nd/3.0/", "by-nc-nd/3.0")]
    [InlineData("https://creativecommons.org/licenses/by/4.0/", "by/4.0")]
    [InlineData("http://creativecommons.org/licenses/by-nc-sa/2.5/it/", "by-nc-sa/2.5")]
    [InlineData("http://creativecommons.org/publicdomain/zero/1.0/", "zero")]
    [InlineData("http://creativecommons.org/publicdomain/mark/1.0/", "mark")]
    [InlineData("http://creativecommons.org/licenses/sampling+/1.0/", null)]
    [InlineData("https://creativecommons.org.example.com/licenses/by/4.0/", null)]
    [InlineData("https://example.com/", null)]
    [InlineData(null, null)]
    public void OnlyKnownLicencesCount(string? address, string? licence) => Assert.Equal(licence, FreeMusic.LicenceOf(address));

    [Theory]
    [InlineData("by/4.0", "credit the artist", "make money")]
    [InlineData("zero", "anyone may use it", "make money")]
    public void TheLicenceIsInPlainWords(string licence, string says, string not)
    {
        string text = ShareText.Details(Sample.Pick() with { Free = new("a", "b.mp3", "B", licence) });
        Assert.Contains(says, text);
        Assert.DoesNotContain(not, text);
        Assert.Contains("whole song", text);
    }

    [Fact]
    public void ALimitedLicenceSaysEveryLimit()
    {
        string text = FreeMusic.Allows("by-nc-nd/3.0");
        Assert.Contains("credit the artist", text);
        Assert.Contains("make money", text);
        Assert.Contains("do not change it or put it in a video", text);
        Assert.Contains("a video with it", FreeMusic.Allows("by-sa/4.0"));
        Assert.DoesNotContain("video", FreeMusic.Allows("by-nc/4.0"));
        Assert.Equal("", FreeMusic.Allows("old"));
    }

    // The years of old records on the Archive are often wrong, so age alone never makes one free.
    [Fact]
    public async Task ABlockedOrRecentArtistIsKnownByNameToo()
    {
        var block = new Block(BlockTarget.Artist, "b539e453-c4fe-47e3-8a07-8517eac74429", "ANA");
        async Task<PickResult> With(FakeMusic music, Choices choices, PickKind kind, Block[] blocks, params DayPicks[] days) =>
            await new Picker(music, Genres, new Random(1)).Pick(new(new(2026, 12, 28), [kind], choices, blocks, days, false), default);
        foreach (var kind in Enum.GetValues<PickKind>())
        {
            Assert.Empty((await With(Music(), Only, kind, [block])).Picks);
            Assert.Empty((await With(Music(), Only, kind, [], Yesterday(Sample.Pick(PickKind.Artist, title: "Ana", artist: "Ana")))).Picks);
        }
        // And the other way round.
        var free = Assert.Single((await Pick(Music(), Only, PickKind.Artist)).Picks);
        var ordinary = new FakeMusic { Genre = (_, _, _) => [FakeMusic.Item(artists: [new("some-id", "Ana", null)])] };
        Assert.Single((await With(ordinary, Choices.Default, PickKind.Song, [])).Picks);
        Assert.Empty((await With(ordinary, Choices.Default, PickKind.Song, [new(BlockTarget.Artist, free.ArtistIds[0], "Ana")])).Picks);
        Assert.Empty((await With(ordinary, Choices.Default, PickKind.Song, [], Yesterday(free))).Picks);
        // Two ordinary artists who share a name are still two artists.
        Assert.Single((await With(ordinary, Choices.Default, PickKind.Song, [block])).Picks);

        static DayPicks Yesterday(Pick pick) => new(new(2026, 12, 27), false, [pick.Kind], [pick], null, true);
    }

    [Fact]
    public async Task AWholeSongWithoutALabelKeepsToTheLyricsChoice()
    {
        var pick = Sample.Pick() with { Free = new("abc", "a.mp3", "S", "by/4.0") };
        Assert.Null(await new PreviewFinder(new Http(new FakeWeb())).Find(pick, LyricsChoice.NonExplicitOnly, default));
    }

    [Fact]
    public async Task AnAlbumIsByItsArtist()
    {
        FreeTrack[] mixed = [new("1.mp3", "One", "A"), new("2.mp3", "Two", "B"), new("3.mp3", "Three", "C"), new("4.mp3", "Four", "Ana"), new("5.mp3", "Five", "D")];
        Assert.Empty((await Pick(Music(tracks: mixed), Only, PickKind.Album)).Picks);
    }

    [Fact]
    public async Task TheArchiveIsReadCarefully()
    {
        const string rows = """
            {"response":{"numFound":3,"docs":[
            {"identifier":"gv-361","title":"[GV-361] Astral - Tears","creator":"Astral","year":2015,"subject":"dub, ambient; drone","licenseurl":"http://creativecommons.org/licenses/by-nc/3.0/"},
            {"identifier":"va1","title":"Mix","creator":"Various Artists","subject":["dub"],"licenseurl":"http://creativecommons.org/licenses/by/3.0/"},
            {"identifier":"lab","title":"Ana - Water","creator":"Dubroom Net Label","subject":["dub"],"licenseurl":"http://creativecommons.org/licenses/by/3.0/"},
            {"identifier":"pod","title":"Dub Podcast 8","creator":"Jumble","subject":["dub"],"licenseurl":"http://creativecommons.org/licenses/by/3.0/"},
            {"identifier":"../evil","title":"X","creator":"Y","subject":["dub"],"licenseurl":"http://creativecommons.org/licenses/by/3.0/"},
            {"identifier":"78_you","title":"YOU'RE MINE","creator":["MERRY MELODY MEN","YOUNG"],"year":"1921","subject":["78rpm","Fox Trot"]},
            {"identifier":"78_new","title":"NEW","creator":["SOMEONE"],"year":1948,"subject":["78rpm"]},
            {"identifier":"wrong","title":"Chants","creator":"Someone","year":1913,"subject":["dub"],"licenseurl":"http://creativecommons.org/licenses/by/3.0/"},
            {"identifier":"p050","title":"(P050) Various - Go 50th","creator":"4ZZZ, Sascha","subject":["dub"],"licenseurl":"http://creativecommons.org/licenses/by/3.0/"}]}}
            """;
        var web = new FakeWeb().Text("advancedsearch", rows);
        var found = await new Archive(new Http(web, new FastClock())).Releases(new(PickKind.Song, ["dub", "fox trot"], null, 0.5), default);
        Assert.Equal(["gv-361", "wrong"], found.Select(row => row.Item));
        Assert.Equal(("Tears", "Astral", 2015, "by-nc/3.0"), (found[0].Title, found[0].Artist, found[0].Year, found[0].Licence));
        Assert.Equal(["dub", "ambient", "drone"], found[0].Tags);
        Assert.Null(found[1].Year);
        Assert.DoesNotContain("georgeblood", web.Asked[0]);
    }

    [Fact]
    public async Task ALongListIsNotAlwaysReadFromTheTop()
    {
        var web = new FakeWeb().Text("advancedsearch", """{"response":{"numFound":5000,"docs":[]}}""");
        await new Archive(new Http(web, new FastClock())).Releases(new(PickKind.Song, ["dub"], [1990, 0], 0.5), default);
        Assert.Equal(2, web.Asked.Count);
        Assert.Contains("page=51", web.Asked[1]);
        string asked = Uri.UnescapeDataString(web.Asked[1]);
        Assert.Contains("[1990 TO 1999]", asked);
        Assert.DoesNotContain("1949", asked);
        var none = new FakeWeb();
        Assert.Empty(await new Archive(new Http(none, new FastClock())).Releases(new(PickKind.Song, ["dub"], [0], 0.5), default));
        Assert.Empty(none.Asked);
    }

    [Fact]
    public async Task OneFileIsTakenForEachSong()
    {
        var web = new FakeWeb().Text("metadata/abc-01", """
            {"metadata":{"identifier":"abc-01"},"files":[
            {"name":"01-one_64kb.mp3","title":"One","track":"2","length":"200","size":"1600000","format":"64Kbps MP3"},
            {"name":"01-one.mp3","title":"01 One","track":"2/9","length":"03:20","size":"6400000","format":"VBR MP3","creator":"Guest"},
            {"name":"02 - Vértigo.mp3","track":"1","length":"250.38","size":"6400000","format":"VBR MP3"},
            {"name":"03.mp3","title":"Ana - 07 - Two hours","track":"3","length":"714","size":"6400000","format":"VBR MP3"},
            {"name":"a.mp3","title":"11. Suite [Part 1]","track":"11","length":"300","size":"6400000","format":"VBR MP3"},
            {"name":"b.mp3","title":"Suite [Part 2]","track":"12","length":"300","size":"6400000","format":"VBR MP3"},
            {"name":"c.mp3","title":"09.11.2001","track":"13","length":"300","size":"6400000","format":"VBR MP3"},
            {"name":"d.mp3","title":"24 - 7","track":"14","length":"300","size":"6400000","format":"VBR MP3"},
            {"name":"04.mp3","title":"Big","length":"300","size":"99000000","format":"VBR MP3"},
            {"name":"05.mp3","title":"Tiny","length":"8","size":"99000","format":"VBR MP3"},
            {"name":"cover.jpg","size":"5"}]}
            """);
        var tracks = await new Archive(new Http(web, new FastClock())).Tracks(Release, default);
        Assert.Equal([new("02 - Vértigo.mp3", "Vértigo", "Ana"), new("01-one.mp3", "One", "Guest"), new("03.mp3", "Two hours", "Ana"),
            new("a.mp3", "Suite [Part 1]", "Ana"), new("b.mp3", "Suite [Part 2]", "Ana"), new("c.mp3", "09.11.2001", "Ana"), new("d.mp3", "24 - 7", "Ana")], tracks);
        var locked = new FakeWeb().Text("metadata/", """{"metadata":{"access-restricted-item":"true"},"files":[{"name":"1.mp3","title":"One","length":"200","size":"1"}]}""");
        Assert.Empty(await new Archive(new Http(locked, new FastClock())).Tracks(Release, default));
    }

    [Fact]
    public async Task ABlockedArtistIsKnownWithAGuestAndWithoutThe()
    {
        FreeTrack[] guest = [new("1.mp3", "One", "Ana feat. Bob")];
        foreach (string name in new[] { "Ana", "The Ana" })
            Assert.Empty((await new Picker(Music(tracks: guest), Genres, new Random(1)).Pick(
                new(new(2026, 12, 28), [PickKind.Song], Only, [new(BlockTarget.Artist, "some-id", name)], [], false), default)).Picks);
    }

    [Fact]
    public void SharingLeadsToTheFreePageAndSaysTheLicence()
    {
        var free = new FreeMusic("abc-01", "a.mp3", "Song", "by-nc/4.0");
        var pick = Sample.Pick() with { Free = free, Links = new Dictionary<string, string> { [FreeMusic.Site] = free.Page } };
        var link = Platforms.Sharing("Spotify", pick);
        Assert.Equal(free.Page, link.Address.AbsoluteUri);
        Assert.Equal("Search Spotify", Platforms.Sharing("Spotify", Sample.Pick()).Label);
        var find = new Find(pick, new(2026, 12, 28), "");
        foreach (string text in new[] { ShareText.For(pick, link), FindMessage.Write(pick, "", "", link), FindsExport.Text([find]) })
        {
            Assert.Contains(free.Page, text);
            Assert.Contains("Creative Commons BY-NC 4.0", text);
        }
        Assert.Equal(("Loading the song...", "Still loading the song."), (ShareText.Looking(pick), ShareText.StillLooking(pick)));
        Assert.True(ShareText.IsLooking("Loading the song...") && ShareText.IsLooking("Finding a preview...") && !ShareText.IsLooking("Copied."));
    }

    // Choices saved by a newer version can name a platform this one does not have.
    [Fact]
    public void AnUnknownPlatformIsNoReasonToStop() => Assert.Equal("Search YouTube", Platforms.For("Something new", Sample.Pick()).Label);

    [Fact]
    public void AFriendGetsTheWholeSongTooAndNothingElseGetsIn()
    {
        var pick = Sample.Pick() with { Free = new("abc-01", "sub/01 song.mp3", "Song", "by/4.0") };
        var link = Platforms.For("Spotify", pick);
        Pick? Sent(Pick sent) => FindMessage.Read(FindMessage.Write(sent, "", "", link), Genres, new CountryCatalogue([]))?.Pick;
        Assert.Equal(pick.Free, Sent(pick)!.Free);
        foreach (var bad in new FreeMusic[] { new("../x", "a.mp3", "S", "by/4.0"), new("abc", "../../a.mp3", "S", "by/4.0"), new("abc", "a.exe", "S", "by/4.0"), new("abc", "a.mp3", "S", "mine") })
            Assert.Null(Sent(pick with { Free = bad })!.Free);
    }

    [Fact]
    public void FreePicksLeadToMoreFreeMusic()
    {
        var pick = Sample.Pick(genreName: "hip hop") with { Free = new("a", "b.mp3", "B", "by/4.0") };
        var links = Platforms.Others(Choices.Default, pick, null);
        Assert.Contains(links, link => link.Address.AbsoluteUri == "https://pixabay.com/music/search/hip%20hop/");
        Assert.Contains(links, link => link.Address.Host == "freemusicarchive.org");
        Assert.DoesNotContain(Platforms.Others(Choices.Default, Sample.Pick(), null), link => link.Address.Host == "pixabay.com");
        Assert.Equal("Opened free hip hop music on Pixabay.", new PickLists(null!).OpenedText(links.First(link => link.Address.Host == "pixabay.com")));
    }
}
