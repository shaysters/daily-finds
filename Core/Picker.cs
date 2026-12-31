namespace DailyFinds;

/// <param name="History">Every stored day. Picks already made for Date belong here too.</param>
public sealed record PickRequest(DateOnly Date, IReadOnlyList<PickKind> Kinds, Choices Choices, IReadOnlyList<Block> Blocks,
    IReadOnlyList<DayPicks> History, bool Surprise);

/// <param name="Problem">Why something is missing, in words for the user, or null.</param>
public sealed record PickResult(IReadOnlyList<Pick> Picks, string? Problem);

public sealed class Picker(IMusicSource music, GenreCatalogue catalogue, Random random, CountryCatalogue? countries = null, Func<string, CancellationToken, Task<AiLevel>>? ai = null)
{
    private const int MostGenres = 12, MostCountries = 8, EnoughCountries = 3, CountryRestDays = 7, MostGenreNames = 30, MostHits = 25, MostAlbumChecks = 5, MostLabels = 15, MostAiChecks = 3, ArtistRestDays = 90;

    private const int MostFreeSearches = 6, FreeGenres = 12, MostFreeReleases = 4, FreeOneIn = 4, FewestSongs = 4;

    private enum Miss { Nothing, Era, Lyrics }

    public static string CannotReach => Words.Of("The music services could not be reached. Daily Finds will try again.");
    public static string Busy => Words.Of("A music service is busy, so the album could not be checked yet. Daily Finds will try again.");

    public async Task<PickResult> Pick(PickRequest ask, CancellationToken c)
    {
        var search = new Search(ask, new BlockRules(ask.Blocks, catalogue), catalogue);
        string? problem = null;
        try
        {
            foreach (var kind in ask.Kinds)
            {
                search.Start();
                if (ask.Choices.Free == FreeChoice.Only)
                {
                    if (await FromFree(search, kind, c).ConfigureAwait(false) is { } free) search.Found.Add(free);
                    else problem ??= search.FreeProblem;
                    continue;
                }
                var pick = await MixedIn(search, kind, c).ConfigureAwait(false) ?? (ask.Choices.Popularity == Popularity.RadioHits && !ask.Surprise
                    ? await FromCharts(search, kind, c).ConfigureAwait(false) : await FromAnywhere(search, kind, c).ConfigureAwait(false));
                if (pick != null) search.Found.Add(pick);
                else problem ??= search.Problem;
            }
        }
        catch (SourceException) { problem = CannotReach; }
        return new(search.Found, problem);
    }

    /// <summary>Free music now and then, but not where it would go against a choice it knows nothing about.</summary>
    private async Task<Pick?> MixedIn(Search search, PickKind kind, CancellationToken c)
    {
        var choices = search.Ask.Choices;
        if (choices.Free != FreeChoice.MixIn || !choices.AllCountries || choices.NativeLanguage || choices.Lyrics != LyricsChoice.Any
            || choices.Popularity is Popularity.WellKnown or Popularity.RadioHits || random.Next(FreeOneIn) != 0) return null;
        try { return await FromFree(search, kind, c).ConfigureAwait(false); }
        catch (SourceException) { return null; }
        finally { search.Start(); }
    }

    private async Task<Pick?> FromFree(Search search, PickKind kind, CancellationToken c)
    {
        var choices = search.Ask.Choices;
        if (choices.Lyrics != LyricsChoice.Any) return null;
        var used = search.Today.Select(pick => pick.GenreId).ToHashSet();
        var able = catalogue.All.Where(search.Allowed).ToArray();
        random.Shuffle(able);
        // Each pick gets its own genre, unless too few are chosen for that. Better known genres come first, since most of the small ones have nothing here.
        able = [.. able.OrderBy(genre => used.Contains(genre.Id)).ThenByDescending(genre => Math.Pow(random.NextDouble(), 1 / Weight(genre)))];
        foreach (var some in able.Chunk(FreeGenres).Take(MostFreeSearches))
        {
            var found = await music.FreeReleases(new(kind, [.. some.Select(genre => genre.Name)], choices.AllEras ? null : [.. choices.Eras.Order()], random.NextDouble()), c).ConfigureAwait(false);
            // A genre first, then a release in it, or the biggest genre would win nearly every time.
            var byGenre = found.Select(release => (Release: release, Genre: release.Tags.Select(catalogue.Find).OfType<Genre>().Distinct().OrderBy(_ => random.Next()).FirstOrDefault(some.Contains)))
                .Where(row => row.Genre != null).GroupBy(row => row.Genre!).OrderBy(group => used.Contains(group.Key.Id)).ThenBy(_ => random.Next())
                .SelectMany(group => group.OrderBy(_ => random.Next()).Take(2)).Take(MostFreeReleases);
            foreach (var (release, genre) in byGenre)
                if (await FreePick(search, kind, release, genre!, c).ConfigureAwait(false) is { } pick) return pick;
        }
        return null;
    }

    private async Task<Pick?> FreePick(Search search, PickKind kind, FreeRelease release, Genre genre, CancellationToken c)
    {
        if (!search.EraFits(release.Year)) return null;
        var ai = release.Year is { } made && AiMusic.TooOld(PickKind.Song, made) ? AiLevel.None : AiMusic.Tagged(release.Tags);
        if (ai != AiLevel.None && search.Ask.Choices.Ai == AiChoice.LeaveOut) return null;
        if (search.ArtistResting([FreeMusic.Artist(release.Artist)], null)) return null;
        var tracks = await music.FreeTracks(release, c).ConfigureAwait(false);
        if (tracks.Count < (kind == PickKind.Album ? FewestSongs : 1)) return null;
        // Many are really collections, or a radio show under its own name.
        if (kind == PickKind.Album && tracks.Count(track => Names.Key(track.Artist) == Names.Key(release.Artist)) * 2 < tracks.Count) return null;
        // An album is heard from its start.
        var track = tracks[kind == PickKind.Album ? 0 : random.Next(tracks.Count)];
        string artist = kind == PickKind.Song ? track.Artist : release.Artist, artistId = FreeMusic.Artist(artist);
        // The song to start with should be the artist's own.
        if (kind == PickKind.Artist && Names.Key(track.Artist) != Names.Key(artist)) return null;
        var (id, title) = kind switch
        {
            PickKind.Song => (FreeMusic.Number(release.Item + "/" + track.File), track.Title),
            PickKind.Album => (FreeMusic.Number(release.Item), release.Title),
            _ => (artistId, artist)
        };
        string[] tags = [.. release.Tags.Select(tag => catalogue.Find(tag)?.Id).Append(genre.Id).OfType<string>().Distinct()];
        string name = NameOf(kind, title, artist);
        if (search.Known(kind, id, name) || search.ArtistResting([artistId], null) || search.Rules.Blocked(kind, id, name, [artistId], tags)
            // The song can name a guest too.
            || search.Rules.Blocked(kind, id, name, [FreeMusic.Artist(release.Artist)], tags)) return null;
        var free = new FreeMusic(release.Item, track.File, track.Title, release.Licence);
        return new(kind, id, title, artist, [artistId], kind == PickKind.Artist ? null : release.Year, genre.Id, genre.Name, await GenreText(genre, c).ConfigureAwait(false),
            search.Ask.Surprise ? $"A surprise day: {genre.Name} is not one of your chosen genres." : "", null, Explicitness.Unknown,
            new Dictionary<string, string> { [FreeMusic.Site] = free.Page }, tags, kind == PickKind.Artist ? track.Title : null, Ai: ai, Free: free);
    }

    /// <summary>Half the picks start from a country, so none is drowned out by the biggest ones. The others start from a genre.</summary>
    private async Task<Pick?> FromAnywhere(Search search, PickKind kind, CancellationToken c)
    {
        var choices = search.Ask.Choices;
        bool only = !choices.AllCountries || choices.NativeLanguage;
        if (countries != null && (only || random.Next(2) == 0))
        {
            try
            {
                var pick = await FromCountries(search, kind, countries, c).ConfigureAwait(false);
                if (pick != null || only || search.AlbumsBusy) return pick;
            }
            catch (SourceException) when (!only) { /* Genres come from another service. */ }
        }
        return await FromGenres(search, kind, c).ConfigureAwait(false);
    }

    private async Task<Pick?> FromCountries(Search search, PickKind kind, CountryCatalogue every, CancellationToken c)
    {
        var choices = search.Ask.Choices;
        var tried = new HashSet<string>();
        bool anyGenre = choices.AllGenres && !search.Ask.Surprise;
        // Each pick gets its own genre, unless too few are chosen for that or nothing else turns up.
        var used = search.Today.Select(pick => pick.GenreId).ToHashSet();
        bool New(Genre genre) => !used.Contains(genre.Id);
        // Genres with no known music only count when nothing else is allowed.
        var able = catalogue.All.Where(search.Allowed).ToArray();
        if (able.Any(genre => genre.Size > 0)) able = [.. able.Where(genre => genre.Size > 0)];
        if (!able.Any(New)) used.Clear();
        var later = new List<(Candidate Item, Genre Genre, Country Country)>();
        for (int attempt = 0; attempt < MostCountries; attempt++)
        {
            if (later.Count > 0 && attempt >= EnoughCountries || DrawCountry(search, every, tried) is not { } country) break;
            tried.Add(country.Code);
            string[] genres = [];
            if (!anyGenre)
            {
                var allowed = able.Where(New).ToArray();
                random.Shuffle(allowed);
                genres = [.. allowed.Take(MostGenreNames).Select(genre => genre.Name)];
                if (genres.Length == 0) return null;
            }
            bool? local = !choices.LocalArtists || choices.Popularity == Popularity.WellKnown ? null : random.Next(2) == 0;
            var found = await music.ByCountry(new(country, kind, genres, local, choices.NativeLanguage, choices.Popularity, random.NextDouble()), c).ConfigureAwait(false);
            // In random order. A small country may have only local artists, or none, so the other half comes after.
            foreach (var item in found.OrderBy(item => local != null && item.Local != local).ThenBy(_ => random.Next()))
            {
                var listed = item.Tags.Select(catalogue.Find).OfType<Genre>().ToArray();
                var genre = listed.FirstOrDefault(row => search.Allowed(row) && New(row)) ?? listed.FirstOrDefault(search.Allowed);
                // Most local artists have no genre listed. They still count when any genre will do.
                if (genre == null && (listed.Length > 0 || !anyGenre)) continue;
                if (genre != null && !New(genre)) { later.Add((item, genre, country)); continue; }
                if (await FirstGood(search, kind, [item], genre, false, null, c, country).ConfigureAwait(false) is { } pick) return pick;
                if (search.AlbumsBusy) return null;
            }
        }
        foreach (var (item, genre, country) in later)
        {
            if (await FirstGood(search, kind, [item], genre, false, null, c, country).ConfigureAwait(false) is { } pick) return pick;
            if (search.AlbumsBusy) return null;
        }
        return null;
    }

    /// <summary>Countries used in the last days wait their turn, unless too few are chosen for that.</summary>
    private Country? DrawCountry(Search search, CountryCatalogue every, HashSet<string> tried)
    {
        var choices = search.Ask.Choices;
        var open = every.All.Where(country => !tried.Contains(country.Code) && Open(choices, country)).ToArray();
        var rested = open.Where(country => !search.CountryResting(Country.Whole(country.Code), Country.Whole)).ToArray();
        // Someone who only chose regions of one country still gets them in turn.
        if (rested.Length == 0) rested = [.. open.Where(country => !search.CountryResting(country.Code, code => code))];
        if (rested.Length > 0) open = rested;
        if (open.Length == 0) return null;
        // Nearly even: a country with 100,000 artists comes up about twice as often as one with 300.
        // A country and its regions share one turn, or those with many regions would drown out the rest.
        static double Weight(Country country) => 1 + Math.Log10(country.Size);
        var turns = open.GroupBy(country => Country.Whole(country.Code)).ToDictionary(group => group.Key, group => group.Max(Weight) / group.Sum(Weight));
        double[] weights = [.. open.Select(country => Weight(country) * turns[Country.Whole(country.Code)])];
        double point = random.NextDouble() * weights.Sum();
        for (int index = 0; index < open.Length; index++)
            if ((point -= weights[index]) < 0) return open[index];
        return open[^1];
    }

    private static bool Open(Choices choices, Country country) => country.Size > 0 && (choices.AllCountries || choices.CountryCodes.Contains(country.Code))
        && (!choices.NativeLanguage || country.Languages.Count > 0);

    private async Task<Pick?> FromGenres(Search search, PickKind kind, CancellationToken c)
    {
        var tried = search.Today.Select(pick => pick.GenreId).ToHashSet();
        for (int attempt = 0; attempt < MostGenres; attempt++)
        {
            // Each pick gets its own genre, unless too few are chosen for that.
            var genre = Draw(search.Ask, tried);
            if (genre == null && search.TriedHere.Count == 0) genre = Draw(search.Ask, []);
            if (genre == null) break;
            tried.Add(genre.Id);
            search.TriedHere.Add(genre.Id);
            if (await FromGenre(search, kind, genre, c).ConfigureAwait(false) is { } pick) return pick;
            if (search.AlbumsBusy) return null;
        }
        return null;
    }

    private async Task<Pick?> FromGenre(Search search, PickKind kind, Genre genre, CancellationToken c)
    {
        var ranges = Ranges(search.Ask.Choices.Popularity);
        foreach (var (from, to) in ranges)
        {
            var found = (await music.ByGenre(genre.Name, from, to, 50, c).ConfigureAwait(false)).ToArray();
            random.Shuffle(found);
            if (await FirstGood(search, kind, found, genre, (from, to) != ranges[0], null, c).ConfigureAwait(false) is { } pick) return pick;
            if (search.AlbumsBusy) return null;
        }
        return null;
    }

    private async Task<Pick?> FromCharts(Search search, PickKind kind, CancellationToken c)
    {
        int newest = search.Ask.Date.Year - 1;
        int[] years = [.. Enumerable.Range(1946, Math.Max(0, newest - 1945)).Where(year => search.Ask.Choices.Eras.Contains(Choices.EraOf(year)))];
        if (years.Length == 0) { search.Misses[Miss.Era] = 1; return null; }
        for (int attempt = 0; attempt < MostHits; attempt++)
        {
            var hits = await music.HitsOf(years[random.Next(years.Length)], c).ConfigureAwait(false);
            if (hits.Count == 0) continue;
            var hit = hits[random.Next(hits.Count)];
            if (await music.Identify(hit, c).ConfigureAwait(false) is not { } item) continue;
            var genre = item.Tags.Select(catalogue.Find).FirstOrDefault(tag => tag != null && search.Allowed(tag));
            if (genre == null) { search.Misses[Miss.Nothing]++; continue; }
            if (await FirstGood(search, kind, [item], genre, false, hit, c).ConfigureAwait(false) is { } pick) return pick;
            if (search.AlbumsBusy) return null;
        }
        return null;
    }

    private async Task<Pick?> FirstGood(Search search, PickKind kind, IReadOnlyList<Candidate> found, Genre? genre, bool widened, Hit? hit, CancellationToken c,
        Country? country = null)
    {
        int labels = 0, checks = 0;
        var albums = new HashSet<string>();
        foreach (var item in found)
        {
            // Known from the start, so no request is spent on them.
            if (search.ArtistResting([item.Artists[0].Id], item.Artists[0].Name)) continue;
            var facts = new AlbumFacts(AlbumCheck.Good);
            if (kind == PickKind.Album)
            {
                if (item.AlbumId.Length == 0 || !albums.Add(item.AlbumId) || search.Known(kind, item.AlbumId, null)) continue;
                if (++checks > MostAlbumChecks) return null;
                facts = await music.CheckAlbum(item.AlbumId, c).ConfigureAwait(false);
                if (facts.Check == AlbumCheck.Unknown) { search.AlbumsBusy = true; return null; }
                if (facts.Check != AlbumCheck.Good) continue;
            }
            var main = item.Artists[0];
            var (id, title, artist, people) = kind switch
            {
                PickKind.Song => (item.RecordingId, item.Song, item.ArtistName, item.Artists),
                PickKind.Album => (item.AlbumId, facts.Title, facts.ArtistName, facts.Artists ?? []),
                _ => (main.Id, main.Name, main.Name, [main])
            };
            int? shown = kind switch { PickKind.Song => item.SongYear, PickKind.Album => facts.Year, _ => main.Began };
            if (!search.EraFits(shown ?? (kind == PickKind.Artist ? item.SongYear : null))) { search.Misses[Miss.Era]++; continue; }
            string[] artistIds = [.. people.Select(person => person.Id)];
            string[] tags = [.. item.Tags.Concat(facts.Tags ?? []).Select(tag => catalogue.Find(tag)?.Id).Append(genre?.Id).OfType<string>().Distinct()];
            string name = NameOf(kind, title, artist);
            if (search.Known(kind, id, name) || search.ArtistResting(artistIds, people.FirstOrDefault()?.Name) || search.Rules.Blocked(kind, id, name, artistIds, tags, people.FirstOrDefault()?.Name)) continue;
            if (++labels > MostLabels) return null;
            // An artist has no label, so the song that led to them stands in.
            var details = await music.Details(kind == PickKind.Album ? kind : PickKind.Song, kind == PickKind.Album ? title : item.Song,
                kind == PickKind.Album ? artist : item.ArtistName, item.Isrc, c).ConfigureAwait(false);
            if (!LyricsFit(search.Ask.Choices.Lyrics, details.Explicitness)) { search.Misses[Miss.Lyrics]++; continue; }
            var level = await AiOf(search.Ask, kind, shown, artistIds, item.Artists.Count == 1 ? details.ArtistLinks.Values.Concat(item.ArtistLinks.Values) : [], c).ConfigureAwait(false);
            if (level != AiLevel.None && search.Ask.Choices.Ai == AiChoice.LeaveOut) continue;
            var links = new Dictionary<string, string>(kind switch { PickKind.Song => item.SongLinks, PickKind.Artist => item.ArtistLinks, _ => new Dictionary<string, string>() });
            foreach (var (platform, link) in kind == PickKind.Artist ? details.ArtistLinks : details.Links)
                if (kind != PickKind.Artist || item.Artists.Count == 1) links.TryAdd(platform, link);
            return new(kind, id, title, artist, artistIds, shown, genre?.Id ?? "", genre?.Name ?? "", genre == null ? null : await GenreText(genre, c).ConfigureAwait(false),
                Reason(search.Ask, kind, genre, widened, hit, country, item.Local), kind == PickKind.Song ? item.Isrc : null, details.Explicitness, links, tags, kind == PickKind.Artist ? item.Song : null, people.Count > 1 ? people[0].Name : null, country?.Code, country?.Name, level);
        }
        return null;
    }

    /// <summary>One old album released on this date. Null with Done false means try again later.</summary>
    public async Task<(Pick? Album, bool Done)> OnThisDay(PickRequest ask, CancellationToken c)
    {
        var search = new Search(ask, new BlockRules(ask.Blocks, catalogue), catalogue);
        try
        {
            var albums = (await music.OnThisDay(ask.Date, c).ConfigureAwait(false)).ToArray();
            random.Shuffle(albums);
            foreach (var album in albums.Take(20))
            {
                if (search.Known(PickKind.Album, album.AlbumId, null)) continue;
                var facts = await music.CheckAlbum(album.AlbumId, c).ConfigureAwait(false);
                if (facts.Check == AlbumCheck.Unknown) return (null, false);
                if (facts.Check != AlbumCheck.Good) continue;
                Genre[] genres = [.. (facts.Tags ?? []).Select(catalogue.Find).OfType<Genre>().Distinct()];
                string[] artistIds = [.. (facts.Artists ?? []).Select(artist => artist.Id)], tags = [.. genres.Select(genre => genre.Id)];
                string name = NameOf(PickKind.Album, facts.Title, facts.ArtistName);
                if (search.Known(PickKind.Album, album.AlbumId, name) || search.Rules.Blocked(PickKind.Album, album.AlbumId, name, artistIds, tags, facts.Artists?.FirstOrDefault()?.Name) || tags.Any(search.Rules.GenreBlocked)) continue;
                var details = await music.Details(PickKind.Album, facts.Title, facts.ArtistName, null, c).ConfigureAwait(false);
                if (!LyricsFit(ask.Choices.Lyrics, details.Explicitness)) continue;
                var level = await AiOf(ask, PickKind.Album, album.Year, artistIds, [], c).ConfigureAwait(false);
                if (level != AiLevel.None && ask.Choices.Ai == AiChoice.LeaveOut) continue;
                var genre = genres.FirstOrDefault();
                return (new(PickKind.Album, album.AlbumId, facts.Title, facts.ArtistName, artistIds, album.Year, genre?.Id ?? "", genre?.Name ?? "",
                    genre == null ? null : await GenreText(genre, c).ConfigureAwait(false), $"First released on this date in {album.Year}.", null, details.Explicitness, details.Links, tags, null, facts.Artists is { Count: > 1 } several ? several[0].Name : null, Ai: level), true);
            }
            return (null, true);
        }
        catch (SourceException) { return (null, false); }
    }

    /// <param name="pages">Artist pages that surely belong to the one artist.</param>
    private async Task<AiLevel> AiOf(PickRequest ask, PickKind kind, int? year, IReadOnlyList<string> artists, IEnumerable<string> pages, CancellationToken c)
    {
        if (AiMusic.TooOld(kind, year)) return AiLevel.None;
        var level = AiMusic.Listed(pages);
        foreach (string id in artists.Take(MostAiChecks))
        {
            // Any warning at all is enough to leave it out.
            if (ai == null || level == AiLevel.Artist || level != AiLevel.None && ask.Choices.Ai == AiChoice.LeaveOut) break;
            level = AiMusic.Max(level, await ai(id, c).ConfigureAwait(false));
        }
        return level;
    }

    public static bool LyricsFit(LyricsChoice choice, Explicitness label) => choice switch
    {
        LyricsChoice.NonExplicitOnly => label == Explicitness.No,
        LyricsChoice.ExplicitOnly => label == Explicitness.Yes,
        _ => true
    };

    public static string NameOf(PickKind kind, string title, string artist) => kind == PickKind.Artist ? artist : Words.Of("{title} by {artist}", title, artist);

    private async Task<string?> GenreText(Genre genre, CancellationToken c)
    {
        if (genre.WikiTitle == null) return null;
        try { return await music.GenreText(genre.WikiTitle, c).ConfigureAwait(false); }
        catch (SourceException) { return null; }
    }

    /// <summary>A family first, evenly, then a genre inside it by weight.</summary>
    internal Genre? Draw(PickRequest ask, HashSet<string> except)
    {
        var rules = new BlockRules(ask.Blocks, catalogue);
        var families = catalogue.All.Where(genre => !except.Contains(genre.Id) && Allowed(ask, rules, genre)).GroupBy(genre => genre.Family).Select(family => family.ToArray()).ToArray();
        if (families.Length == 0) return null;
        var family = families[random.Next(families.Length)];
        double[] weights = [.. family.Select(Weight)];
        return family[Among(weights)];
    }

    private int Among(double[] weights)
    {
        double point = random.NextDouble() * weights.Sum();
        for (int index = 0; index < weights.Length; index++)
            if ((point -= weights[index]) < 0) return index;
        return weights.Length - 1;
    }

    internal static double Weight(Genre genre) => genre.Size == 0 ? 0.1 : 1 + Math.Log10(1 + genre.Size);

    private static bool Allowed(PickRequest ask, BlockRules rules, Genre genre) =>
        !rules.GenreBlocked(genre.Id) && (ask.Choices.AllGenres || ask.Choices.GenreIds.Contains(genre.Id)) != ask.Surprise;

    private static (int From, int To)[] Ranges(Popularity popularity) => popularity switch
    {
        Popularity.HiddenGems => [(0, 20), (0, 100)],
        Popularity.WellKnown => [(80, 100), (0, 100)],
        _ => [(0, 100)]
    };

    private static string Reason(PickRequest ask, PickKind kind, Genre? genre, bool widened, Hit? hit, Country? country, bool local)
    {
        if (country != null)
        {
            string why = country.IsLanguage ? $"{(kind == PickKind.Artist ? "Found through a song titled" : "Titled")} in {country.Name}." : local ? $"Local music from {country.Name}, with few known listeners." : $"From {country.Name}.";
            if (ask.Choices.NativeLanguage && !country.IsLanguage) why += (kind == PickKind.Artist ? " Found through a song titled" : " Titled") + " in one of the country's own languages.";
            if (ask.Surprise) why += $" A surprise day: {genre?.Name} is not one of your chosen genres.";
            return genre == null ? why + " No genre is listed." : why;
        }
        if (genre == null) return "";
        if (hit != null) return $"A US chart hit from {hit.Year}, in {genre.Name}.";
        if (ask.Surprise) return $"A surprise day: {genre.Name} is not one of your chosen genres.";
        string start = ask.Choices.AllGenres ? $"From {genre.Name}, drawn from every genre" : $"From {genre.Name}, one of your genres";
        string range = ask.Choices.Popularity switch { Popularity.HiddenGems => "hidden gems", Popularity.WellKnown => "well known", _ => "" };
        return range == "" ? start + "." : widened ? $"{start}. Nothing fit your {range} setting here, so this may not match it." : $"{start}, in your {range} range.";
    }

    private sealed class Search(PickRequest ask, BlockRules rules, GenreCatalogue catalogue)
    {
        internal PickRequest Ask => ask;
        internal BlockRules Rules => rules;
        internal List<Pick> Found { get; } = [];
        internal HashSet<string> TriedHere { get; } = [];
        internal Dictionary<Miss, int> Misses { get; } = [];
        internal bool AlbumsBusy;

        internal void Start()
        {
            TriedHere.Clear();
            AlbumsBusy = false;
            foreach (var miss in Enum.GetValues<Miss>()) Misses[miss] = 0;
        }

        internal IEnumerable<Pick> Today => Found.Concat(ask.History.Where(day => day.Date == ask.Date).SelectMany(day => day.Picks));
        private IEnumerable<Pick> Everything => Found.Concat(ask.History.SelectMany(All));
        private static IEnumerable<Pick> All(DayPicks day) => day.OnThisDay == null ? day.Picks : day.Picks.Append(day.OnThisDay);

        internal bool Allowed(Genre genre) => Picker.Allowed(ask, rules, genre) && catalogue.Find(genre.Id) != null;
        internal bool EraFits(int? year) => ask.Choices.AllEras || year is { } known && ask.Choices.Eras.Contains(Choices.EraOf(known));
        internal bool Known(PickKind kind, string id, string? name) => Everything.Any(pick => pick.Kind == kind &&
            (pick.Id == id || name != null && kind != PickKind.Artist && Names.SameWork(NameOf(kind, pick.Title, pick.ArtistName), name)));

        internal bool CountryResting(string code, Func<string, string> of) => Found
            .Concat(ask.History.Where(day => Math.Abs(day.Date.DayNumber - ask.Date.DayNumber) <= CountryRestDays).SelectMany(day => day.Picks))
            .Any(pick => pick.CountryCode != null && of(pick.CountryCode) == code);

        internal bool ArtistResting(IReadOnlyList<string> artists, string? main) => Found.Any(pick => FreeMusic.SameArtist(artists, main, pick)) || ask.History.Any(day =>
            Math.Abs(day.Date.DayNumber - ask.Date.DayNumber) <= ArtistRestDays && day.Picks.Any(pick => FreeMusic.SameArtist(artists, main, pick)));

        internal string FreeProblem => ask.Choices.Lyrics != LyricsChoice.Any
            ? Words.Of("Free music has no label for explicit lyrics. To hear it, choose any songs under Lyrics in Settings, or do not choose only free music.")
            : Words.Of("No new free music fit your genre and era choices this time. The app will keep trying. Choosing more of them in Settings will help.");
        internal string Problem => AlbumsBusy ? Busy :
            Misses[Miss.Era] > 0 && Misses[Miss.Era] >= Misses[Miss.Lyrics] ? Words.Of("Nothing new fit the eras you chose. Choosing more eras in Settings will help.") :
            Misses[Miss.Lyrics] > 0 ? Words.Of("Nothing new fit your lyrics choice, because most of what was found had no matching label.") :
            ask.Choices.Popularity == Popularity.RadioHits && !ask.Surprise ? ask.Choices.AllGenres ? Words.Of("No new radio hit fit your choices this time. The app will keep trying.") : Words.Of("No new radio hit fit your choices this time. The app will keep trying. Choosing more genres in Settings can help.") :
            !ask.Choices.AllCountries || ask.Choices.NativeLanguage ? Words.Of("Nothing new fit your country, language and genre choices. Choosing more countries in Settings will help.") :
            ask.Surprise ? Words.Of("Nothing new was found for this surprise day yet. The app will keep trying.") :
            Words.Of("Nothing new was found in the genres you chose. Choosing more genres in Settings will help.");
    }
}
