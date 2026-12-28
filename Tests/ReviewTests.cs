namespace DailyFinds;

/// <summary>Faults found by the review, kept fixed.</summary>
public class ReviewTests
{
    private static readonly GenreCatalogue Genres = new([new("r1", "rock", "Rock", [], 100, null), new("j1", "jazz", "Jazz", [], 100, null), new("s1", "samba", "Brazilian", [], 100, null)]);
    private static readonly CountryCatalogue Places = new([new("GH", "Ghana", "Africa", ["aka"], 670)]);

    [Fact]
    public async Task TodayCanBeShownWhileMusicIsStillBeingSearched()
    {
        using var folder = new TempFolder();
        using var hang = new ManualResetEventSlim();
        var music = new FakeMusic { Genre = (_, _, _) => { hang.Wait(); return [FakeMusic.Item()]; } };
        var library = new Library(folder.Path);
        var service = new DayService(library, new Picker(music, Genres, new Random(1)), Genres, new FastClock());
        var search = Task.Run(() => service.GetToday(CancellationToken.None));
        while (music.Asked == 0) await Task.Delay(5);
        var ready = Task.Run(service.Ready);
        bool prompt = await Task.WhenAny(ready, Task.Delay(2000)) == ready;
        hang.Set();
        await search;
        Assert.True(prompt);
    }

    [Fact]
    public async Task ADayStoredDuringASearchIsNotReplaced()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        var stored = Sample.Day("2026-12-27", Sample.Pick(id: "kept"));
        var music = new FakeMusic { Genre = (_, _, _) => { if (library.Days.Count == 0) library.AddDay(stored); return [FakeMusic.Item()]; } };
        var result = await new DayService(library, new Picker(music, Genres, new Random(1)), Genres, new FastClock()).GetToday(CancellationToken.None);
        Assert.Equal("kept", Assert.Single(result.Day!.Picks).Id);
        Assert.Equal("kept", Assert.Single(library.Days[0].Picks).Id);
    }

    [Theory]
    [InlineData("की", "का")]
    [InlineData("กี", "กู")]
    [InlineData("かき", "がぎ")]
    public void MarksThatChangeTheWordCount(string one, string other) => Assert.False(Names.Same(one, other));

    [Theory]
    [InlineData("Beyoncé", "beyonce")]
    [InlineData("Ελλάδα", "ελλαδα")]
    [InlineData("مُحَمَّد", "محمد")]
    public void AccentsStillDoNotCount(string one, string other) => Assert.True(Names.Same(one, other));

    private static async Task<Pick[]> Many(Choices choices, FakeMusic music)
    {
        var picks = new List<Pick>();
        for (int seed = 0; seed < 300; seed++)
            picks.AddRange((await new Picker(music, Genres, new Random(seed), Places).Pick(new(new(2026, 12, 27), [PickKind.Song], choices, [], [], false), CancellationToken.None)).Picks);
        return [.. picks];
    }

    [Fact]
    public async Task WellKnownNeverMeansLocal()
    {
        var asked = new List<CountryAsk>();
        var music = new FakeMusic { Country = ask => { asked.Add(ask); return [FakeMusic.Item()]; } };
        var picks = await Many(Choices.Default with { NativeLanguage = true, Popularity = Popularity.WellKnown }, music);
        Assert.All(asked, ask => Assert.Null(ask.LocalFirst));
        Assert.All(picks, pick => Assert.DoesNotContain("few known listeners", pick.Reason));
    }
}

public class LongRunTests
{
    [Fact]
    public async Task SixtyDaysNeverRepeatEvenWhenTheSameMusicKeepsComingUp()
    {
        var genres = new GenreCatalogue([new("r1", "rock", "Rock", [], 100, null), new("j1", "jazz", "Jazz", [], 100, null)]);
        var places = new CountryCatalogue([new("GH", "Ghana", "Africa", ["aka"], 670), new("IS", "Iceland", "Europe", ["isl"], 900)]);
        var pool = Enumerable.Range(0, 400).Select(number => FakeMusic.Item("m" + number, tags: ["rock"], artists: [new("artist-m" + number / 2, "Artist " + number / 2, null)])).ToArray();
        var music = new FakeMusic { Genre = (_, _, _) => pool, Country = _ => pool };
        music.Album = id => new(AlbumCheck.Good, "Album " + id, pool[int.Parse(id[1..])].ArtistName, pool[int.Parse(id[1..])].Artists, 1991, []);
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        var clock = new FastClock();
        for (int day = 0; day < 60; day++)
        {
            clock.Set(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero).AddDays(day));
            var service = new DayService(library, new Picker(music, genres, new Random(day), places), genres, clock);
            Assert.Equal(3, (await service.GetToday(CancellationToken.None)).Day!.Picks.Count);
            await service.PrepareTomorrow(CancellationToken.None);
        }
        var picks = library.Days.SelectMany(day => day.Picks).ToArray();
        Assert.Equal(180, picks.Length);
        Assert.Equal(180, picks.Select(pick => pick.ArtistIds[0]).Distinct().Count());
        Assert.Contains(picks, pick => pick.CountryCode != null);
        Assert.Contains(picks, pick => pick.CountryCode == null);
    }

    [Theory]
    [InlineData(true, 16)]
    [InlineData(false, 3)]
    public async Task ABusyMusicBrainzGetsMorePatienceThanAMissingConnection(bool busy, int least)
    {
        var web = new FakeWeb();
        if (busy) web.Text("musicbrainz", "{}", System.Net.HttpStatusCode.ServiceUnavailable);
        else web.OnRequest = () => throw new HttpRequestException("no connection");
        await Assert.ThrowsAsync<SourceException>(() => new Http(web, new FastClock()).Json("https://musicbrainz.org/ws/2/x", CancellationToken.None));
        Assert.InRange(web.Asked.Count, least, busy ? 25 : 3);
    }

    [Fact]
    public async Task AServiceThatAsksForAPauseGetsIt()
    {
        var clock = new FastClock();
        var times = new List<DateTimeOffset>();
        var web = new FakeWeb().Text("wikipedia", "{}", System.Net.HttpStatusCode.TooManyRequests, ("Retry-After", "30"));
        web.OnRequest = () => times.Add(clock.GetUtcNow());
        await Assert.ThrowsAsync<SourceException>(() => new Http(web, clock).Json("https://en.wikipedia.org/x", CancellationToken.None));
        Assert.True(times[1] - times[0] >= TimeSpan.FromSeconds(30));
        Assert.True(times.Count >= 3);
    }
}
