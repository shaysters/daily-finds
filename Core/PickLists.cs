namespace DailyFinds;

/// <summary>One line of a list. Pick is null while that row is still empty.</summary>
public sealed record PickEntry(string Text, DateOnly Date, Pick? Pick, bool OnThisDay = false, Find? Find = null, string Details = "");

/// <summary>What the lists say, the same in every version of the app.</summary>
public sealed class PickLists(Library library)
{
    public string Row(Pick pick, string? label = null) => ShareText.Row(pick, label, AiMusic.Of(pick, library));
    public string Details(Pick pick) => ShareText.Details(pick, AiMusic.Of(pick, library));

    /// <param name="about">The line about the artist, if there is one.</param>
    public static string Whole(string details, string? about) =>
        string.Join("\r\n", new[] { details, about ?? "" }.Where(part => part != "")) is { Length: > 0 } text ? text : Words.Of("Nothing more is known about this one.");

    private static string OnThisDay => Words.Of("On this day");
    private static string Looking(PickKind kind) => kind switch { PickKind.Song => Words.Of("Song: still looking"), PickKind.Artist => Words.Of("Artist: still looking"), _ => Words.Of("Album: still looking") };

    public IReadOnlyList<PickEntry> Today(DayPicks? day, DateOnly date)
    {
        var rows = (day?.Wanted ?? library.Choices.Kinds).Order().Select(kind => day?.Picks.FirstOrDefault(pick => pick.Kind == kind) is { } pick
            ? new PickEntry(Row(pick), date, pick, Details: Details(pick))
            : new PickEntry(Looking(kind), date, null, Details: Words.Of("This row fills in by itself as soon as something is found."))).ToList();
        if (day?.OnThisDay == null && (day?.OnThisDayOff == true || day?.OnThisDayDone != true && !library.Choices.OnThisDay)) return rows;
        rows.Add(day?.OnThisDay is { } old ? new(Row(old, OnThisDay), date, old, true, Details: Details(old))
            : day?.OnThisDayDone == true ? new(Words.Of("On this day: no album found for this date"), date, null, true)
            : new(Words.Of("On this day: still looking"), date, null, true));
        return rows;
    }

    /// <param name="none">What to say while nothing is saved at all.</param>
    public IReadOnlyList<PickEntry> Finds(string search, PickKind? kind, string none)
    {
        string words = Names.Key(search);
        bool all = string.IsNullOrWhiteSpace(search);
        // Some titles are only a sign, such as ÷, and a key has no signs.
        bool signs = !search.Any(letter => char.IsLetterOrDigit(letter) || char.IsSurrogate(letter));
        bool Has(string text) => signs ? text.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) : Names.Key(text).Contains(words, StringComparison.Ordinal);
        PickEntry[] rows = [.. library.Finds.Reverse().Where(find => kind == null || find.Pick.Kind == kind)
            .Where(find => all || Has($"{find.Pick.Title} {find.Pick.ArtistName} {find.Pick.GenreName} {find.Note} {find.From} {string.Join(' ', Pages(find.Pick)?.Names ?? [])}"))
            .Select(find => new PickEntry(string.Join(", ", new[] { Row(find.Pick), find.From == null ? "" : Words.Of("from {name}", find.From), find.Note == "" ? "" : Words.Of("note: {note}", find.Note) }.Where(part => part != "")), find.Found, find.Pick, Find: find,
                Details: string.Join("\r\n", new[] { find.From == null ? Words.Of("Found on {date}.", find.Found.ToString("D")) : Words.Of("Added on {date}.", find.Found.ToString("D")), find.Note == "" ? "" : Words.Of("Note: {note}", find.Note), Details(find.From == null ? find.Pick : find.Pick with { Reason = "" }) }.Where(part => part != ""))))];
        return rows.Length > 0 ? rows : [new(library.Finds.Count == 0 ? none : Words.Of("No finds match."), default, null)];
    }

    /// <param name="shown">The day the Today list shows, which can still be an earlier one.</param>
    public IReadOnlyList<PickEntry> History(DateOnly today, DateOnly shown)
    {
        PickEntry[] rows = [.. library.Days.Where(day => day.Date < today && day.Date != shown).Reverse().SelectMany(day =>
            day.Picks.Select(pick => new PickEntry($"{day.Date:D}, {Row(pick)}", day.Date, pick, Details: Details(pick)))
                .Concat(day.OnThisDay is { } old ? [new($"{day.Date:D}, {Row(old, OnThisDay)}", day.Date, old, true, Details: Details(old))] : []))];
        return rows.Length > 0 ? rows : [new(Words.Of("Earlier days will be listed here."), default, null)];
    }

    public string StreakText(DateOnly today)
    {
        if (!library.Choices.ShowStreak) return "";
        var (current, best) = Streak.Count(library.ActiveDates, today);
        return Words.Count("Listening streak: {count} day. Best: {best}.", "Listening streak: {count} days. Best: {best}.", current, best);
    }

    public ArtistMore? Pages(Pick pick) => pick.ArtistIds.Count > 0 ? library.Pages(pick.ArtistIds[0]) : null;
    /// <summary>The pick with everything that is known about where it can be heard.</summary>
    public Pick Linked(Pick pick) => Platforms.With(pick, Pages(pick));

    /// <summary>Where the whole of it can be heard, in words, for when there is no preview.</summary>
    public (string What, string Platform, bool Exact) Whole(Pick pick)
    {
        string platform = Platforms.Full(library.Choices, Linked(pick));
        return (pick.Kind switch { PickKind.Song => Words.Of("the full song"), PickKind.Album => Words.Of("the full album"), _ => Words.Of("this artist's songs") }, platform, Platforms.For(platform, Linked(pick)).Exact);
    }

    /// <summary>For when there is no preview, but the whole can be heard elsewhere.</summary>
    public string NoPreview(Pick pick)
    {
        var (_, platform, exact) = Whole(pick);
        return (pick.Kind, exact) switch
        {
            (PickKind.Song, true) => Words.Of("No preview found. Press Enter again for the full song on {place}.", platform),
            (PickKind.Album, true) => Words.Of("No preview found. Press Enter again for the full album on {place}.", platform),
            (_, true) => Words.Of("No preview found. Press Enter again for this artist's songs on {place}.", platform),
            (PickKind.Song, _) => Words.Of("No preview found. Press Enter again to search {place} for the full song.", platform),
            (PickKind.Album, _) => Words.Of("No preview found. Press Enter again to search {place} for the full album.", platform),
            _ => Words.Of("No preview found. Press Enter again to search {place} for this artist's songs.", platform)
        };
    }

    public string OpenedText(PlatformLink link) => link.Opened;
}

public static class Keeping
{
    /// <summary>Saves a pick to Finds, or changes the note of one that is there.</summary>
    /// <returns>True when it is new.</returns>
    public static bool Keep(this Library library, Pick pick, DateOnly date, string note)
    {
        var saved = library.Find(pick);
        library.SaveFinds(saved == null ? library.Finds.Append(new(pick, date, note)) : library.Finds.Select(find => find == saved ? find with { Note = note } : find));
        return saved == null;
    }

    /// <summary>By its number, because syncing can have replaced the find a window still holds.</summary>
    public static void Remove(this Library library, Pick pick) => library.SaveFinds(library.Finds.Where(find => find.Pick.Kind != pick.Kind || find.Pick.Id != pick.Id));

    public static Find? Find(this Library library, Pick pick) => library.Finds.FirstOrDefault(find => find.Pick.Kind == pick.Kind && find.Pick.Id == pick.Id);

    /// <summary>The user's own note, never one that came from a friend.</summary>
    public static string OwnNote(this Library library, Pick pick) =>
        library.Finds.FirstOrDefault(find => find.From == null && find.Pick.Kind == pick.Kind && find.Pick.Id == pick.Id)?.Note ?? "";

    /// <summary>Also true when it was found under another number.</summary>
    public static bool HasFind(this Library library, Pick pick)
    {
        string name = Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName);
        return library.Finds.Any(find => find.Pick.Kind == pick.Kind && (find.Pick.Id == pick.Id || (pick.Kind == PickKind.Artist ? Names.Same(find.Pick.ArtistName, name) : Names.SameWork(Picker.NameOf(find.Pick.Kind, find.Pick.Title, find.Pick.ArtistName), name))));
    }

    public static void Never(this Library library, Block block) =>
        library.SaveBlocks(library.Blocks.Where(row => row.Target != block.Target || row.Id != block.Id).Append(block));
}

/// <summary>The notification with the day's picks.</summary>
public static class DayNotice
{
    /// <summary>True once for each day's picks.</summary>
    public static bool Due(DateOnly today, DateOnly? lastShown) =>
        // A date more than a time zone ahead was kept while the clock was wrong.
        lastShown is not { } last || last.DayNumber - today.DayNumber is < 0 or > 1;

    /// <summary>Saves the choices. Turning the notice on should not set it off straight away, for picks already there.</summary>
    public static void Save(Library library, Choices next, DateTimeOffset localNow)
    {
        bool turnedOn = next.Notify && !library.Choices.Notify;
        library.SaveChoices(next);
        var today = DayService.DayAt(localNow, library);
        if (turnedOn && Due(today, library.LastNotice)) library.SaveNotice(today);
    }

    public static string Text(DayPicks day) =>
        string.Join("\r\n", day.Picks.Select(pick => $"{ShareText.KindName(pick.Kind)}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}"));

    public static string Waiting => Words.Of("New picks are waiting for you.");
    private const int DaysAhead = 7;

    /// <summary>The notifications of the next days, for a phone that has to be told ahead of time. Picks that are ready are named.</summary>
    /// <param name="fingerprint">Of the choices now. Picks prepared for other choices will not be shown.</param>
    public static IReadOnlyList<(DateTime When, string Text, bool Quiet)> Coming(Library library, DateTime localNow, string fingerprint)
    {
        var choices = library.Choices;
        if (!library.HasChoices || !choices.Notify) return [];
        var ready = library.Prepared is { } prepared && (prepared.Shown || prepared.Fingerprint == fingerprint) ? prepared.Day : null;
        // These will not be shown.
        if (choices.Ai == AiChoice.LeaveOut && ready != null) ready = ready with { Picks = [.. ready.Picks.Where(pick => AiMusic.Of(pick, library) == AiLevel.None)] };
        if (ready?.Picks.Count == 0) ready = null;
        var first = Next(localNow, choices.NewDayAt);
        return [.. Enumerable.Range(0, DaysAhead + 1).Select(day => first.AddDays(day)).Where(when => library.Day(DateOnly.FromDateTime(when)) == null).Take(DaysAhead)
            .Select(when => (when, ready?.Date == DateOnly.FromDateTime(when) ? Text(ready).ReplaceLineEndings("\n") : Waiting, choices.NewDayAt < new TimeOnly(6, 0)))];
    }

    /// <summary>When the next day starts, on the user's own clock.</summary>
    public static DateTime Next(DateTime localNow, TimeOnly newDayAt) =>
        localNow.Date + newDayAt.ToTimeSpan() is var today && today > localNow ? today : today.AddDays(1);
}
