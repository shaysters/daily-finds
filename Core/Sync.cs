using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DailyFinds;

/// <summary>Something with the moment it last changed. Null when it was removed.</summary>
public sealed record Stamped<T>(long At, T? Value) where T : class;

/// <summary>Everything one device tells another.</summary>
public sealed record SyncDoc(int Format, ImmutableDictionary<string, Stamped<Find>> Finds, ImmutableDictionary<string, Stamped<Block>> Blocks, Stamped<Choices> Choices,
    ImmutableArray<DayPicks> Days, Prepared? Next, ImmutableArray<DateOnly> Active);

/// <summary>What is synced, with when each thing changed or was removed.</summary>
/// <param name="Joining">Until the first time this device hears from the others. What it had before then has time 0.</param>
public sealed record SyncLog(ImmutableDictionary<string, Stamped<Find>> Finds, ImmutableDictionary<string, Stamped<Block>> Blocks, Stamped<Choices> Choices, bool Joining = false)
{
    internal long Newest => Finds.Values.Select(row => row.At).Concat(Blocks.Values.Select(row => row.At)).Append(Choices.At).Max();
}

/// <summary>The other device has a version that this one cannot read.</summary>
public sealed class SyncTooNewException() : Exception(Words.Of("The other device has a newer version of Daily Finds. Update this one to sync again."));

/// <summary>Puts what two devices have together, in whatever way it gets from one to the other. Use it on the thread of the window, so nothing is saved in between.</summary>
public sealed class Sync(Library library, DayService days)
{
    internal const int Format = 1;
    private const int MostBytes = 100_000_000;
    // Far beyond any date, and far from where one more would be too much.
    private const long LatestTime = long.MaxValue / 2;
    private static readonly JsonSerializerOptions Options = new() { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, Converters = { new JsonStringEnumConverter() } };

    public bool On => library.SyncLog != null;

    /// <param name="joining">The device that joins takes over the music choices of the other one. Finds and Never again of both are put together.</param>
    public void TurnOn(bool joining) => library.Together(() =>
    {
        Check();
        // Again would forget what was removed.
        if (On) return;
        long at = joining ? 0 : library.Stamp();
        library.SaveSyncLog(new(WithUnknown(ImmutableDictionary<string, Stamped<Find>>.Empty, library.Finds, Key, at), WithUnknown(ImmutableDictionary<string, Stamped<Block>>.Empty, library.Blocks, Key, at),
            new(at, Music(library.Choices)), joining));
    });

    /// <summary>Everything stays on this device.</summary>
    public void TurnOff() => library.SaveSyncLog(null);

    public byte[] Export()
    {
        byte[] made = [];
        library.Together(() =>
        {
            var log = Settled();
            made = Write(new(Format, log.Finds, log.Blocks, log.Choices, [.. library.Days], library.Prepared, [.. library.ActiveDates]));
        });
        return made;
    }

    /// <returns>Whether today's picks changed.</returns>
    /// <exception cref="SyncTooNewException">The other device is newer. Nothing was changed.</exception>
    /// <exception cref="InvalidDataException">It could not be read or not be saved.</exception>
    public bool Import(byte[] received) => Import([received]);

    /// <summary>Takes in what several devices sent as if it came from one. One after another, only the first would meet a device that joins.</summary>
    public bool Import(IReadOnlyList<byte[]> received)
    {
        SyncDoc[] docs = [.. received.Select(Read)];
        if (docs.Length == 0) return false;
        var doc = docs.Aggregate((one, other) => one with { Finds = Newest(one.Finds, other.Finds), Blocks = Newest(one.Blocks, other.Blocks), Choices = Later(one.Choices, other.Choices) });
        bool changed = false;
        days.Together(() =>
        {
            var own = Settled();
            var theirs = new SyncLog(doc.Finds, doc.Blocks, doc.Choices);
            long now = library.Stamp(own, theirs);
            var next = new SyncLog(own.Joining ? Joined(own.Finds, doc.Finds, Both, now) : Newest(own.Finds, doc.Finds),
                own.Joining ? Joined(own.Blocks, doc.Blocks, Both, now) : Newest(own.Blocks, doc.Blocks), Later(own.Choices, doc.Choices));
            // The log first. If this is cut off, the lists are put right from it.
            if (own.Joining || Differ(own.Finds, next.Finds) || Differ(own.Blocks, next.Blocks) || !ReferenceEquals(own.Choices, next.Choices)) library.SaveSyncLog(next);
            library.Settle();
            var latest = days.Today.AddDays(1);
            foreach (var date in docs.SelectMany(one => one.Active)) if (date <= latest) library.MarkActive(date);
            // Last, because the choices decide whether what is ready for tomorrow still counts.
            changed = days.Receive(docs.SelectMany(one => one.Days), null);
            // Only when all that was shown anywhere is known.
            foreach (var one in docs) changed |= days.Receive([], one.Next);
        });
        return changed;
    }

    /// <exception cref="UnreadableCopyException">It is damaged, and no device can use it.</exception>
    internal static void Look(byte[] copy)
    {
        try { Read(copy); }
        catch (InvalidDataException error) { throw new UnreadableCopyException(error); }
    }

    /// <summary>For a place that keeps one copy for all devices. Use it after <see cref="Import"/> of the same copy.</summary>
    /// <returns>The copy with what this device adds, or null when it has all of it already.</returns>
    public byte[]? Shared(byte[] copy)
    {
        var there = Read(copy);
        byte[]? made = null;
        library.Together(() =>
        {
            var log = Settled();
            var rows = there.Days.ToDictionary(day => day.Date);
            bool more = false;
            foreach (var day in library.Days)
            {
                // What the copy has of a day stays, or two devices with different picks would go on replacing each other's.
                if (!rows.TryGetValue(day.Date, out var kept)) { rows[day.Date] = day; more = true; continue; }
                Pick[] fresh = [.. day.Picks.Where(pick => kept.Missing().Contains(pick.Kind) && kept.Picks.All(seen => seen.Id != pick.Id))];
                bool album = day.OnThisDayDone && !kept.OnThisDayDone;
                if (fresh.Length == 0 && !album) continue;
                rows[day.Date] = kept with
                {
                    Picks = [.. kept.Picks.Concat(fresh).OrderBy(pick => pick.Kind)], OnThisDay = album ? day.OnThisDay : kept.OnThisDay,
                    OnThisDayDone = kept.OnThisDayDone || album, OnThisDayOff = album ? day.OnThisDayOff : kept.OnThisDayOff
                };
                more = true;
            }
            // A day far ahead comes from a wrong clock, and would keep all others out.
            var ready = there.Next?.Day.Date <= days.Today.AddDays(2) ? there.Next : null;
            var next = library.Prepared is { } own && (ready == null || own.Day.Date >= ready.Day.Date) ? own : ready;
            DateOnly[] active = [.. there.Active.Union(library.ActiveDates).Order()];
            if (!more && Print(next) == Print(there.Next) && active.Length == there.Active.Length && Alike(log.Finds, there.Finds) && Alike(log.Blocks, there.Blocks)
                && log.Choices.At == there.Choices.At && Print(log.Choices.Value!) == Print(there.Choices.Value!)) return;
            made = Write(new(Format, log.Finds, log.Blocks, log.Choices, [.. rows.Values.OrderBy(day => day.Date)], next, [.. active]));
        });
        return made;

        static bool Alike<T>(ImmutableDictionary<string, Stamped<T>> one, ImmutableDictionary<string, Stamped<T>> other) where T : class =>
            one.Count == other.Count && one.All(row => other.GetValueOrDefault(row.Key) is { } same && same.At == row.Value.At && Print(same.Value) == Print(row.Value.Value));
    }

    private static byte[] Write(SyncDoc doc)
    {
        using var packed = new MemoryStream();
        using (var zip = new GZipStream(packed, CompressionLevel.Fastest)) JsonSerializer.Serialize(zip, doc, Options);
        return packed.ToArray();
    }

    private static SyncDoc Read(byte[] received)
    {
        try
        {
            using var zip = new GZipStream(new MemoryStream(received), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            byte[] part = new byte[81920];
            for (int read; (read = zip.Read(part)) > 0;)
            {
                if (plain.Length + read > MostBytes) throw new InvalidDataException("This is too large.");
                plain.Write(part, 0, read);
            }
            byte[] all = plain.ToArray();
            using (var look = JsonDocument.Parse(all))
                if (look.RootElement.TryGetProperty(nameof(SyncDoc.Format), out var format) && format.GetInt32() > Format) throw new SyncTooNewException();
            var doc = JsonSerializer.Deserialize<SyncDoc>(all, Options) ?? throw new InvalidDataException("This is empty.");
            if (doc.Days.IsDefault || doc.Active.IsDefault || !Sound(new SyncLog(doc.Finds, doc.Blocks, doc.Choices)) || !doc.Days.All(Sound)
                || doc.Days.DistinctBy(day => day.Date).Count() != doc.Days.Length || doc.Next != null && !Sound(doc.Next.Day))
                throw new InvalidDataException("Something is missing or wrong.");
            return doc;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or NotSupportedException) { throw new InvalidDataException("This could not be read.", error); }
    }

    private void Check()
    {
        // An unreadable file looks empty, and must never remove anything elsewhere.
        if (library.DamagedFiles.Count > 0) throw new InvalidDataException(Words.Of("Some saved files could not be read, so this device cannot sync."));
    }

    /// <summary>The log, after everything here has been put right.</summary>
    private SyncLog Settled()
    {
        Check();
        if (!On) throw new InvalidOperationException("Syncing is off.");
        library.Settle();
        return library.SyncLog!;
    }

    /// <summary>Whether nothing in it could stop the app later. The reader does not look inside lists, and takes any number for a choice.</summary>
    internal static bool Sound(SyncLog log) =>
        log.Finds.All(row => row.Value is { At: >= 0 and <= LatestTime } && (row.Value.Value is not { } find || Sound(find.Pick) && row.Key == Key(find))) &&
        log.Blocks.All(row => row.Value is { At: >= 0 and <= LatestTime } && (row.Value.Value is not { } block || Enum.IsDefined(block.Target) && row.Key == Key(block))) &&
        log.Choices is { At: >= 0 and <= LatestTime, Value: { } choices } && Sound(choices);

    private static bool Sound(Choices choices) => choices.Kinds.All(Enum.IsDefined) && choices.Kinds.Distinct().Count() == choices.Kinds.Count && choices.SurpriseOn.All(Enum.IsDefined) &&
        choices.GenreIds.All(id => id is not null) && choices.CountryCodes.All(code => code is not null) && choices.Platforms.All(name => name is not null) && Enum.IsDefined(choices.Popularity) &&
        Enum.IsDefined(choices.Lyrics) && Enum.IsDefined(choices.Ai) && Enum.IsDefined(choices.Free) && Enum.IsDefined(choices.Appearance) && Enum.IsDefined(choices.Closing);

    private static bool Sound(DayPicks? day) => day != null && day.Wanted.All(Enum.IsDefined) && day.Wanted.Distinct().Count() == day.Wanted.Count && day.Picks.All(Sound) &&
        day.Picks.All(pick => day.Wanted.Contains(pick.Kind)) && day.Picks.DistinctBy(pick => pick.Kind).Count() == day.Picks.Count && (day.OnThisDay == null || Sound(day.OnThisDay));

    private static bool Sound(Pick? pick) => pick != null && Enum.IsDefined(pick.Kind) && Enum.IsDefined(pick.Explicitness) && Enum.IsDefined(pick.Ai) &&
        pick.ArtistIds.All(id => id is not null) && pick.TagGenreIds.All(id => id is not null) && pick.Links.Values.All(link => link is not null);

    /// <summary>What the user changed or removed gets the time of now. The rest keeps its own.</summary>
    internal static ImmutableDictionary<string, Stamped<T>> Changes<T>(ImmutableDictionary<string, Stamped<T>> known, IEnumerable<T> before, IEnumerable<T> after, Func<T, string> key, long now) where T : class
    {
        var (old, here) = (Keyed(before, key), Keyed(after, key));
        var next = known.ToBuilder();
        foreach (var (name, value) in here)
            if (!known.ContainsKey(name) || old.GetValueOrDefault(name) is not { } was || !ReferenceEquals(was, value) && Print(was) != Print(value)) next[name] = new(now, value);
        foreach (string name in old.Keys) if (!here.ContainsKey(name)) next[name] = new(now, null);
        return next.ToImmutable();
    }

    internal static ImmutableDictionary<string, Stamped<T>> WithUnknown<T>(ImmutableDictionary<string, Stamped<T>> known, IEnumerable<T> here, Func<T, string> key, long at) where T : class
    {
        var next = known.ToBuilder();
        foreach (var (name, value) in Keyed(here, key)) if (!known.ContainsKey(name)) next[name] = new(at, value);
        return next.ToImmutable();
    }

    /// <summary>The first time, nothing this device had before is lost to something removed elsewhere long ago.</summary>
    private static ImmutableDictionary<string, Stamped<T>> Joined<T>(ImmutableDictionary<string, Stamped<T>> own, ImmutableDictionary<string, Stamped<T>> other, Func<T, T, T> both, long now) where T : class
    {
        var next = Newest(own, other).ToBuilder();
        foreach (var (key, row) in own)
        {
            if (row is not { At: 0, Value: { } mine }) continue;
            var theirs = other.GetValueOrDefault(key);
            var kept = theirs?.Value == null ? mine : both(mine, theirs.Value);
            next[key] = theirs?.Value != null && Print(kept) == Print(theirs.Value) ? theirs : new(now, kept);
        }
        return next.ToImmutable();
    }

    /// <summary>A note is never lost to an empty one.</summary>
    private static Find Both(Find own, Find other) => own.Note != "" && (other.Note == "" || own.Found > other.Found) ? own : other;
    private static Block Both(Block own, Block other) => other with { Wider = own.Wider || other.Wider, ListedUnder = own.ListedUnder || other.ListedUnder };

    private static ImmutableDictionary<string, Stamped<T>> Newest<T>(ImmutableDictionary<string, Stamped<T>> own, ImmutableDictionary<string, Stamped<T>> other) where T : class
    {
        var next = own.ToBuilder();
        foreach (var (key, row) in other) next[key] = own.GetValueOrDefault(key) is { } mine ? Later(mine, row) : row;
        return next.ToImmutable();
    }

    /// <summary>At exactly the same moment, every device still has to choose the same one.</summary>
    private static Stamped<T> Later<T>(Stamped<T> own, Stamped<T> other) where T : class =>
        other.At > own.At || other.At == own.At && string.CompareOrdinal(Print(other.Value), Print(own.Value)) > 0 ? other : own;

    private static bool Differ<T>(ImmutableDictionary<string, Stamped<T>> one, ImmutableDictionary<string, Stamped<T>> other) where T : class =>
        one.Count != other.Count || other.Any(row => !ReferenceEquals(one.GetValueOrDefault(row.Key), row.Value));

    /// <summary>What was here stays in its order, and what is new comes after it.</summary>
    internal static List<T> Put<T>(IEnumerable<T> here, Func<T, string> key, ImmutableDictionary<string, Stamped<T>> rows) where T : class
    {
        var order = here.Select(key).Distinct().ToList();
        var known = order.ToHashSet();
        return [.. order.Concat(rows.Keys.Where(one => !known.Contains(one)).Order(StringComparer.Ordinal)).Select(one => rows.GetValueOrDefault(one)?.Value).OfType<T>()];
    }

    internal static bool Same<T>(IReadOnlyList<T> one, IReadOnlyList<T> other) where T : class =>
        one.Count == other.Count && one.Zip(other).All(pair => ReferenceEquals(pair.First, pair.Second) || Print(pair.First) == Print(pair.Second));

    internal static string Key(Find find) => $"{find.Pick.Kind}:{find.Pick.Id}";
    internal static string Key(Block block) => $"{block.Target}:{block.Id}";
    private static Dictionary<string, T> Keyed<T>(IEnumerable<T> rows, Func<T, string> key) => rows.GroupBy(key).ToDictionary(group => group.Key, group => group.First());

    /// <summary>The choices without those that belong to one device.</summary>
    internal static Choices Music(Choices choices) => OnThisDevice(choices, Choices.Default);

    internal static Choices OnThisDevice(Choices music, Choices device) => music with
    {
        Notify = device.Notify, StartWithWindows = device.StartWithWindows, Appearance = device.Appearance, CheckUpdates = device.CheckUpdates, InstallUpdates = device.InstallUpdates, Closing = device.Closing
    };

    // A set has no order of its own, and gets another one each time the app starts.
    internal static string Print<T>(T value) => value is Choices choices
        ? JsonSerializer.Serialize(choices with { GenreIds = [], Eras = [], SurpriseOn = [], CountryCodes = [] }, Options)
            + string.Join(',', choices.GenreIds.Order(StringComparer.Ordinal)) + "|" + string.Join(',', choices.Eras.Order()) + "|" + string.Join(',', choices.SurpriseOn.Order()) + "|" + string.Join(',', choices.CountryCodes.Order(StringComparer.Ordinal))
        : JsonSerializer.Serialize(value, Options);
}
