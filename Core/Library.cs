namespace DailyFinds;

/// <summary>Everything the user keeps. A pick that has been stored for a day can never be replaced through this class.</summary>
public sealed class Library
{
    private readonly Lock gate = new();
    private readonly JsonStore<DayPicks[]> days;
    private readonly JsonStore<Find[]> finds;
    private readonly JsonStore<Block[]> blocks;
    private readonly JsonStore<Choices> choices;
    private readonly JsonStore<DateOnly[]> active;
    private readonly JsonStore<Prepared?[]> prepared;
    private readonly JsonStore<DateOnly[]> notice;
    private readonly JsonStore<string[]> version;
    private readonly JsonStore<ArtistAbout[]> artists;
    private readonly JsonStore<ArtistMore[]> pages;

    public Library(string folder)
    {
        days = new(folder, "Days.json", [], rows => NoNulls(rows) && rows.DistinctBy(day => day.Date).Count() == rows.Length);
        finds = new(folder, "Finds.json", [], NoNulls);
        blocks = new(folder, "Blocks.json", [], NoNulls);
        choices = new(folder, "Choices.json", Choices.Default);
        active = new(folder, "Activity.json", []);
        prepared = new(folder, "Prepared.json", [], disposable: true);
        notice = new(folder, "Notice.json", [], disposable: true);
        version = new(folder, "Version.json", [], NoNulls, disposable: true);
        artists = new(folder, "Artists.json", [], NoNulls, disposable: true);
        pages = new(folder, "ArtistPages.json", [], NoNulls, disposable: true);
        HasChoices = choices.Existed;
        Folder = folder;
        DamagedFiles = [.. new (string Name, bool Damaged)[] { (days.Name, days.Damaged), (finds.Name, finds.Damaged), (blocks.Name, blocks.Damaged),
            (choices.Name, choices.Damaged), (active.Name, active.Damaged) }.Where(file => file.Damaged).Select(file => file.Name)];
    }

    private static bool NoNulls<T>(T[] rows) where T : class => rows.All(row => row is not null);

    public string Folder { get; }
    public IReadOnlyList<string> DamagedFiles { get; }
    /// <summary>False when it is not known what the user chose or blocked. Nothing may be picked then, because a pick stays for good.</summary>
    public bool CanPick => !choices.Damaged && !blocks.Damaged;
    public bool HasChoices { get; private set; }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<DayPicks> Days => days.Value;
    public IReadOnlyList<Find> Finds => finds.Value;
    public IReadOnlyList<Block> Blocks => blocks.Value;
    public Choices Choices => choices.Value;
    public IReadOnlyList<DateOnly> ActiveDates => active.Value;
    public Prepared? Prepared => prepared.Value.FirstOrDefault();

    public DayPicks? Day(DateOnly date) => Days.FirstOrDefault(day => day.Date == date);

    public void AddDay(DayPicks day)
    {
        lock (gate)
        {
            if (Day(day.Date) != null) throw new InvalidOperationException("This day already has its picks.");
            days.Save([.. Days.Append(day).OrderBy(row => row.Date)]);
        }
    }

    /// <summary>Adds picks that were still missing. Anything already stored must stay as it is.</summary>
    public DayPicks FillDay(DateOnly date, IEnumerable<Pick> found, Pick? onThisDay, bool onThisDayDone = false, bool onThisDayOff = false)
    {
        lock (gate)
        {
            var day = Day(date) ?? throw new InvalidOperationException("This day has not started.");
            var picks = day.Picks.ToList();
            foreach (var pick in found)
            {
                var stored = picks.FirstOrDefault(row => row.Kind == pick.Kind);
                if (stored?.Id == pick.Id) continue;
                if (stored != null || !day.Wanted.Contains(pick.Kind)) throw new InvalidOperationException("A pick cannot be changed.");
                picks.Add(pick);
            }
            if (day.OnThisDayDone && onThisDay != null && onThisDay.Id != day.OnThisDay?.Id)
                throw new InvalidOperationException("On this day cannot be changed.");
            var filled = day with
            {
                Picks = [.. picks.OrderBy(pick => pick.Kind)],
                OnThisDay = day.OnThisDay ?? onThisDay,
                OnThisDayOff = day.OnThisDayOff || onThisDayOff && !day.OnThisDayDone,
                OnThisDayDone = day.OnThisDayDone || onThisDayDone || onThisDay != null
            };
            days.Save([.. Days.Select(row => row.Date == date ? filled : row)]);
            return filled;
        }
    }

    public void SaveFinds(IEnumerable<Find> next) { lock (gate) finds.Save([.. next]); }
    public void SaveBlocks(IEnumerable<Block> next) { lock (gate) blocks.Save([.. next]); }
    public void SaveChoices(Choices next) { lock (gate) { choices.Save(next); HasChoices = true; } }
    public void SavePrepared(Prepared? next) { lock (gate) prepared.Save(next == null ? [] : [next]); }

    /// <summary>The last day the daily notification was shown.</summary>
    public DateOnly? LastNotice => notice.Value.Length > 0 ? notice.Value[0] : null;
    public void SaveNotice(DateOnly date) { lock (gate) notice.Save([date]); }

    /// <summary>The newest version that has been opened here, or null when only versions before 1.0.3 were.</summary>
    public Version? SeenVersion => version.Value.Length > 0 && Version.TryParse(version.Value[0], out var seen) ? seen : null;
    public void SaveSeenVersion(Version seen) { lock (gate) version.Save([seen.ToString()]); }

    public ArtistAbout? Artist(string id) => artists.Value.FirstOrDefault(artist => artist.Id == id);
    public void SaveArtist(ArtistAbout artist) { lock (gate) artists.Save([.. artists.Value.Where(row => row.Id != artist.Id).Append(artist)]); }

    public ArtistMore? Pages(string id) => pages.Value.FirstOrDefault(artist => artist.Id == id);
    public void SavePages(ArtistMore artist) { lock (gate) pages.Save([.. pages.Value.Where(row => row.Id != artist.Id).Append(artist)]); }

    public void MarkActive(DateOnly date)
    {
        lock (gate)
            if (!ActiveDates.Contains(date)) active.Save([.. ActiveDates.Append(date).Order()]);
    }
}
