using System.Text.Json;

namespace DailyFinds;

/// <param name="Day">Null when nothing at all could be found yet.</param>
public sealed record DayResult(DayPicks? Day, string? Problem);

/// <summary>Gives each date its picks once. What has been stored for a day is only ever added to.</summary>
public sealed class DayService(Library library, Picker picker, GenreCatalogue catalogue, TimeProvider time)
{
    public static string Unreadable => Words.Of("Your settings or your Never again list could not be read, so no new music is chosen until they can be.");
    private const int MostMissedDays = 7, ArtistRestDays = 90;
    // Held while searching, which can take minutes. Showing a day must never wait for it.
    private readonly SemaphoreSlim gate = new(1);
    private readonly Lock storing = new();

    /// <summary>A stored day gained a pick. Raised on a background thread.</summary>
    public event Action<DayPicks>? DayFilled;

    public DateOnly Today => DayAt(time.GetLocalNow(), library);

    /// <summary>The day whose picks count now. A day starts at the time the user chose, and one that has been shown is never taken back by choosing a later time.</summary>
    public static DateOnly DayAt(DateTimeOffset localNow, Library library)
    {
        var date = DateOnly.FromDateTime(localNow.DateTime);
        return TimeOnly.FromDateTime(localNow.DateTime) >= library.Choices.NewDayAt || library.Day(date) != null ? date : date.AddDays(-1);
    }

    /// <summary>Today's picks if they can be shown without asking any service.</summary>
    public DayPicks? Ready() => Stored();

    public async Task<DayResult> GetToday(CancellationToken c)
    {
        await gate.WaitAsync(c).ConfigureAwait(false);
        try
        {
            if (Stored() is { } ready) return new(ready, null);
            return await Make(Today, library.Choices.Kinds, c).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    /// <summary>Fills rows that are still empty, today first.</summary>
    /// <returns>Why something is still missing, or null.</returns>
    public async Task<string?> FillMissing(CancellationToken c)
    {
        await gate.WaitAsync(c).ConfigureAwait(false);
        try
        {
            if (!library.CanPick) return Stored() is { Complete: true } ? null : Unreadable;
            string? problem = null;
            foreach (var day in library.Days.Where(day => !day.Complete && Today.DayNumber - day.Date.DayNumber is >= 0 and <= MostMissedDays).Reverse().ToArray())
            {
                var missing = day.Missing().ToArray();
                string? trouble = missing.Length == 0 ? null : (await Make(day.Date, missing, c).ConfigureAwait(false)).Problem;
                if (day.Date == Today) problem = trouble;
                if (day.OnThisDayDone) continue;
                bool off = !library.Choices.OnThisDay;
                var (album, done) = off ? (null, true) : await picker.OnThisDay(Request(day.Date, [], day.Surprise), c).ConfigureAwait(false);
                if (!done) continue;
                DayPicks filled;
                lock (storing)
                {
                    // Another device can have filled it during the search.
                    if (library.Day(day.Date)!.OnThisDayDone) continue;
                    filled = library.FillDay(day.Date, [], album, onThisDayDone: true, onThisDayOff: off);
                }
                DayFilled?.Invoke(filled);
            }
            return problem;
        }
        finally { gate.Release(); }
    }

    /// <summary>Keeps the next day ready, hidden from the user, and makes it again when their choices change.</summary>
    public async Task PrepareTomorrow(CancellationToken c)
    {
        await gate.WaitAsync(c).ConfigureAwait(false);
        try
        {
            // Syncing can start tomorrow, or change the choices, while this searches.
            var date = Today.AddDays(1);
            if (!library.CanPick || library.Day(date) != null || Stored() is { } shown && shown.Date > Today) return;
            string print = Fingerprint();
            var choices = library.Choices;
            var day = Prepared is { } kept && kept.Fingerprint == print && kept.Day.Date == date ? kept.Day
                : new DayPicks(date, IsSurprise(choices, date), choices.Kinds, [], null, false);
            foreach (var kind in day.Missing().ToArray())
            {
                if (!day.Missing().Contains(kind)) continue;
                var found = await picker.Pick(Request(date, [kind], day.Surprise, day), c).ConfigureAwait(false);
                lock (storing)
                {
                    if (library.Day(date) != null || Fingerprint() != print) return;
                    // What another device has shown, or has ready too, stays. Only its gaps are filled.
                    if (Prepared is { } now && now.Fingerprint == print && now.Day.Date == date) day = now.Day;
                    Pick[] fresh = [.. found.Picks.Where(pick => day.Missing().Contains(pick.Kind))];
                    if (fresh.Length == 0) continue;
                    day = day with { Picks = [.. day.Picks.Concat(fresh).OrderBy(pick => pick.Kind)] };
                    library.SavePrepared(new(print, day, Prepared is { Shown: true } ready && ready.Day.Date == date));
                }
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>Gives picks to days the app was not opened, up to the last seven.</summary>
    public async Task FillMissedDays(CancellationToken c)
    {
        await gate.WaitAsync(c).ConfigureAwait(false);
        try
        {
            var today = Today;
            if (library.Days.LastOrDefault(day => day.Date < today) is not { } last) return;
            int gap = Math.Min(MostMissedDays, today.DayNumber - last.Date.DayNumber - 1);
            for (int back = gap; back > 0; back--)
            {
                // Another device can have sent it by now.
                if (library.Day(today.AddDays(-back)) != null) continue;
                if ((await Make(today.AddDays(-back), library.Choices.Kinds, c).ConfigureAwait(false)).Day == null) return;
                lock (storing) library.FillDay(today.AddDays(-back), [], null, onThisDayDone: true);
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>Keeps searching and other changes out while syncing. The days always come before the library, or two threads could wait for each other for good.</summary>
    internal void Together(Action work) { lock (storing) library.Together(work); }

    /// <summary>Takes over the days of another device. What was shown here stays as it is, and only empty rows are filled.</summary>
    /// <returns>Whether today's picks changed.</returns>
    internal bool Receive(IEnumerable<DayPicks> days, Prepared? next)
    {
        lock (storing)
        {
            var today = Today;
            // A day this device had ready, or already passed, is its own.
            StoredNow();
            var before = library.Day(today);
            DayPicks? ahead = null;
            library.DaysOnce(() =>
            {
                foreach (var day in days.OrderBy(day => day.Date))
                {
                    // The clock of the other device is ahead, or it is somewhere with a later time.
                    if (day.Date > today) { ahead ??= day; continue; }
                    if (library.Day(day.Date) is not { } own) { library.AddDay(day); continue; }
                    Pick[] fresh = [.. day.Picks.Where(pick => own.Missing().Contains(pick.Kind) && !own.Picks.Any(seen => seen.Id == pick.Id))];
                    bool album = !own.OnThisDayDone && day.OnThisDayDone;
                    if (fresh.Length > 0 || album) library.FillDay(day.Date, fresh, album ? day.OnThisDay : null, album, album && day.OnThisDayOff);
                }
            });
            var tomorrow = today.AddDays(1);
            string print = Fingerprint();
            // What another device has shown comes before anything that is only ready.
            var ready = Prepared is { } kept && kept.Day.Date == tomorrow && kept.Fingerprint == print ? kept : null;
            if (ahead?.Date == tomorrow)
            {
                // The first one that was shown stays, or two that were shown would go on replacing each other.
                if (ready is not { Shown: true }) library.SavePrepared(new(print, ahead, Shown: true));
            }
            else if (next != null && next.Day.Date == tomorrow && (next.Shown || next.Fingerprint == print) && library.Day(tomorrow) == null)
            {
                if (ready == null || (next.Shown != ready.Shown ? next.Shown : Better(next.Day, ready.Day))) library.SavePrepared(next);
            }
            // Another device had today ready since yesterday, and nothing was shown anywhere yet.
            if (next?.Day.Date == today && (next.Shown || next.Fingerprint == print) && library.Day(today) == null) { library.SavePrepared(next); StoredNow(); }
            return !ReferenceEquals(before, library.Day(today));
        }

        // The same answer on every device, whoever asks.
        static bool Better(DayPicks one, DayPicks other) => one.Picks.Count != other.Picks.Count ? one.Picks.Count > other.Picks.Count
            : string.CompareOrdinal(string.Join('|', one.Picks.Select(pick => pick.Id)), string.Join('|', other.Picks.Select(pick => pick.Id))) < 0;
    }

    /// <summary>Only on the weekdays the user chose, and only when some genres are left to be surprised by.</summary>
    internal bool IsSurprise(Choices choices, DateOnly date)
    {
        return choices.SurpriseOn.Contains(date.DayOfWeek) && GenresLeft(choices);
    }

    private bool GenresLeft(Choices choices)
    {
        if (choices.AllGenres) return false;
        var rules = new BlockRules(library.Blocks, catalogue);
        return catalogue.All.Any(genre => !choices.GenreIds.Contains(genre.Id) && !rules.GenreBlocked(genre.Id));
    }

    private DayPicks? Stored()
    {
        lock (storing) return StoredNow();
    }

    private DayPicks? StoredNow()
    {
        var today = Today;
        KeepPassed(today);
        if (library.Day(today) is { } day) return day;
        // The clock went back: stay with the newest day already seen. When earlier days are stored too and it is more than
        // a time zone away, the clock was ahead by mistake, and that day waits for its own date. So does one more than a month away.
        if (library.Days.LastOrDefault() is { } newest && newest.Date > today && (newest.Date.DayNumber - today.DayNumber == 1 || library.Days[0].Date > today && newest.Date.DayNumber - today.DayNumber <= 31)) return newest;
        if (Prepared is not { } prepared || prepared.Day.Date != today || prepared.Fingerprint != Fingerprint()) return null;
        var usable = Usable(prepared.Day);
        if (usable.Length == 0) return null;
        library.AddDay(prepared.Day with { Picks = usable });
        // The day itself is saved. What was prepared for it is harmless, and the next one takes its place.
        try { library.SavePrepared(null); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        return library.Day(today);
    }

    /// <summary>A day that was ready but never opened keeps its picks, because a phone may have named them in a notification.</summary>
    private void KeepPassed(DateOnly today)
    {
        if (Prepared is not { } prepared || prepared.Day.Date >= today || library.Day(prepared.Day.Date) != null || prepared.Fingerprint != Fingerprint()) return;
        if (Usable(prepared.Day) is { Length: > 0 } usable) library.AddDay(prepared.Day with { Picks = usable, OnThisDayDone = true });
    }

    private Pick[] Usable(DayPicks day)
    {
        return [.. day.Picks.Where(StillNew)];

        // The answer about AI can come after the pick was prepared.
        bool StillNew(Pick pick) => !(library.Choices.Ai == AiChoice.LeaveOut && AiMusic.Of(pick, library) != AiLevel.None) && !library.Days.Any(old => old.Picks.Any(seen => seen.Kind == pick.Kind && seen.Id == pick.Id ||
            Math.Abs(old.Date.DayNumber - day.Date.DayNumber) <= ArtistRestDays && FreeMusic.SameArtist(pick.ArtistIds, pick.MainArtist ?? pick.ArtistName, seen)));
    }

    /// <summary>Finds and stores picks one at a time, so whatever was found stays if the connection drops.</summary>
    private async Task<DayResult> Make(DateOnly date, IReadOnlyList<PickKind> kinds, CancellationToken c)
    {
        var day = library.Day(date);
        if (!library.CanPick) return new(day, Unreadable);
        var choices = library.Choices;
        bool surprise = day?.Surprise ?? IsSurprise(choices, date);
        string? problem = null;
        foreach (var kind in kinds)
        {
            if (day != null && !day.Missing().Contains(kind)) continue;
            var found = await picker.Pick(Request(date, [kind], surprise), c).ConfigureAwait(false);
            problem ??= found.Problem;
            if (found.Picks.Count > 0)
            {
                lock (storing)
                {
                    // The prepared day may have been shown while this was searching. It stays, and its gaps are filled later.
                    if (day == null && library.Day(date) is { } shown) return new(shown, null);
                    if (day == null) library.AddDay(day = new(date, surprise, choices.Kinds, found.Picks, null, false));
                    // Another device can have filled this row during the search.
                    else if (library.Day(date) is { } now && now.Picks.Any(pick => pick.Kind == kind)) { day = now; continue; }
                    else day = library.FillDay(date, found.Picks, null);
                }
                DayFilled?.Invoke(day);
            }
            else if (found.Problem == Picker.CannotReach) break;
        }
        return new(day, problem);
    }

    private PickRequest Request(DateOnly date, IReadOnlyList<PickKind> kinds, bool surprise, DayPicks? hidden = null)
    {
        // What is ready for another day is spoken for.
        if (hidden == null && Prepared is { } prepared && prepared.Day.Date != date && library.Day(prepared.Day.Date) == null) hidden = prepared.Day;
        return new(date, kinds, library.Choices, library.Blocks, hidden == null ? library.Days : [.. library.Days, hidden],
            // A row left empty on a surprise day can still be filled after every genre was ticked.
            surprise && GenresLeft(library.Choices));
    }

    /// <summary>What is ready for another day. What another device has shown counts whatever is chosen here since. Up to 1.0.3, the Never again list was noted in the order it was added, and what was made ready then still counts too.</summary>
    private Prepared? Prepared => library.Prepared is { } kept && (kept.Shown || kept.Fingerprint == Fingerprint(library.Blocks)) ? kept with { Fingerprint = Fingerprint() } : library.Prepared;

    // Two devices can have the list in another order.
    internal string Fingerprint() => Fingerprint(library.Blocks.OrderBy(block => block.Target).ThenBy(block => block.Id, StringComparer.Ordinal));

    private string Fingerprint(IEnumerable<Block> blocks)
    {
        var choices = library.Choices;
        return JsonSerializer.Serialize(new
        {
            choices.Kinds, choices.AllGenres, Genres = choices.GenreIds.Order(StringComparer.Ordinal), Eras = choices.Eras.Order(), choices.Popularity, choices.Lyrics,
            Surprise = choices.SurpriseOn.Order(), choices.AllCountries, Countries = choices.CountryCodes.Order(StringComparer.Ordinal), choices.LocalArtists, choices.NativeLanguage, choices.Ai, choices.Free,
            Blocks = blocks
        });
    }
}
