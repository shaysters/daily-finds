namespace DailyFinds;

/// <summary>Everything the user keeps. A pick that has been stored for a day can never be replaced through this class.</summary>
public sealed class Library
{
    private readonly Lock gate = new();
    private readonly TimeProvider time;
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
    private readonly JsonStore<SyncLog[]> sync;

    public Library(string folder, TimeProvider? time = null)
    {
        this.time = time ?? TimeProvider.System;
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
        sync = new(folder, "Sync.json", [], rows => NoNulls(rows) && rows.All(Sync.Sound), disposable: true);
        HasChoices = choices.Existed;
        Folder = folder;
        DamagedFiles = [.. new (string Name, bool Damaged)[] { (days.Name, days.Damaged), (finds.Name, finds.Damaged), (blocks.Name, blocks.Damaged),
            (choices.Name, choices.Damaged), (active.Name, active.Damaged) }.Where(file => file.Damaged).Select(file => file.Name)];
        // A list that cannot be saved now is put right the next time.
        try { Settle(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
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
            Changed?.Invoke();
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
            Changed?.Invoke();
            return filled;
        }
    }

    /// <summary>Null while syncing is off. It is always saved before the lists, so a list that is gone, older or half done is put right from it.</summary>
    internal SyncLog? SyncLog => sync.Value.FirstOrDefault();
    internal void SaveSyncLog(SyncLog? log) { lock (gate) sync.Save(log == null ? [] : [log]); }

    /// <summary>Something that is synced was saved. Raised while the library is locked, so only take note of it.</summary>
    public event Action? Changed;

    /// <summary>Keeps every other change out while several are made.</summary>
    internal void Together(Action work) { lock (gate) work(); }

    /// <summary>The time for a change: always later than anything seen, also when the clock of another device is ahead.</summary>
    internal long Stamp(params SyncLog?[] seen) => Math.Max(time.GetUtcNow().Ticks, 1 + seen.OfType<SyncLog>().Select(log => log.Newest).DefaultIfEmpty(0).Max());

    /// <summary>Makes the lists what the log says. What only the lists have is added to it.</summary>
    internal void Settle()
    {
        lock (gate)
        {
            if (SyncLog is not { } log || DamagedFiles.Count > 0) return;
            long now = Stamp(log);
            var full = log with { Finds = Sync.WithUnknown(log.Finds, finds.Value, Sync.Key, now), Blocks = Sync.WithUnknown(log.Blocks, blocks.Value, Sync.Key, now) };
            if (!ReferenceEquals(full.Finds, log.Finds) || !ReferenceEquals(full.Blocks, log.Blocks)) sync.Save([full]);
            var found = Sync.Put(finds.Value, Sync.Key, full.Finds);
            if (!Sync.Same(found, finds.Value)) finds.Save([.. found.OrderBy(find => find.Found)]);
            var blocked = Sync.Put(blocks.Value, Sync.Key, full.Blocks);
            if (!Sync.Same(blocked, blocks.Value)) blocks.Save([.. blocked]);
            if (HasChoices && Sync.Print(Sync.Music(Choices)) == Sync.Print(full.Choices.Value!)) return;
            choices.Save(Sync.OnThisDevice(full.Choices.Value!, Choices));
            HasChoices = true;
        }
    }

    /// <summary>Notes what the user changed before it is saved, and takes that back when it cannot be saved.</summary>
    private void Noted(Func<SyncLog, long, SyncLog> change, Action save)
    {
        if (SyncLog is not { } old) { save(); return; }
        var next = change(old, Stamp(old));
        if (next == old) { save(); return; }
        sync.Save([next]);
        try { save(); }
        catch
        {
            try { sync.Save([old]); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    public void SaveFinds(IEnumerable<Find> next)
    {
        lock (gate)
        {
            Find[] rows = [.. next];
            Noted((log, now) => log with { Finds = Sync.Changes(log.Finds, finds.Value, rows, Sync.Key, now) }, () => finds.Save(rows));
            Changed?.Invoke();
        }
    }

    public void SaveBlocks(IEnumerable<Block> next)
    {
        lock (gate)
        {
            Block[] rows = [.. next];
            Noted((log, now) => log with { Blocks = Sync.Changes(log.Blocks, blocks.Value, rows, Sync.Key, now) }, () => blocks.Save(rows));
            Changed?.Invoke();
        }
    }

    public void SaveChoices(Choices next)
    {
        lock (gate)
        {
            var music = Sync.Music(next);
            Noted((log, now) => Sync.Print(music) == Sync.Print(Sync.Music(Choices)) ? log : log with { Choices = new(now, music) }, () => choices.Save(next));
            HasChoices = true;
            Changed?.Invoke();
        }
    }

    public void SavePrepared(Prepared? next)
    {
        lock (gate)
        {
            // Saving the same again must not start syncing again.
            if (System.Text.Json.JsonSerializer.Serialize(next) == System.Text.Json.JsonSerializer.Serialize(Prepared)) return;
            prepared.Save(next == null ? [] : [next]);
            Changed?.Invoke();
        }
    }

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

    /// <summary>Saves the days once after many were added or filled. A year of them would take far too long one by one.</summary>
    internal void DaysOnce(Action work) { lock (gate) days.Once(work); }

    public void MarkActive(DateOnly date) => MarkAllActive([date]);

    internal void MarkAllActive(IEnumerable<DateOnly> dates)
    {
        lock (gate)
        {
            DateOnly[] all = [.. ActiveDates.Union(dates).Order()];
            if (all.Length == ActiveDates.Count) return;
            active.Save(all);
            Changed?.Invoke();
        }
    }
}
