namespace DailyFinds;

/// <summary>Everything the windows of the Mac and Linux apps work with. Used on the main thread.</summary>
internal sealed partial class Services
{
    private readonly Http http;
    private readonly Dictionary<string, ArtistAbout> learned = [];
    private readonly Dictionary<string, Task> asking = [];
    private readonly HashSet<string> warned = [];
    private readonly CancellationTokenSource closing = new();
    private Task? work;
    private bool again;
    private string? problem;

    internal Services(string folder, HttpMessageHandler? web = null, TimeProvider? time = null, WifiPlaces? places = null, GoogleApp? google = null)
    {
        time ??= TimeProvider.System;
        http = new(web);
        Library = new(folder);
        Genres = GenreCatalogue.Load();
        Countries = CountryCatalogue.Load();
        Guide = new(http, Library, time);
        Days = new(Library, new Picker(new MusicService(http), Genres, Random.Shared, Countries, Guide.Ai), Genres, time);
        Lists = new(Library);
        Finder = new(http, Guide);
        turns = new(Post, () => Harmless || !Unanswered);
        Syncing = new(Library, Days, Vault(folder), turns.Run, System.Environment.MachineName, time, places ?? (System.Environment.GetEnvironmentVariable("DAILYFINDS_ONLY_HERE") == "1" ? WifiPlaces.Here : null), web, google ?? GoogleHere, codes: CodeSync.Service);
    }

    internal Library Library { get; }
    internal GenreCatalogue Genres { get; }
    internal CountryCatalogue Countries { get; }
    internal ArtistGuide Guide { get; }
    internal DayService Days { get; }
    internal PickLists Lists { get; }
    internal PreviewFinder Finder { get; }
    internal Syncing Syncing { get; }
    private readonly WindowTurns turns;
    /// <summary>True while the window for syncing is open. It saves nothing that it showed, so what comes in need not wait for it.</summary>
    internal bool Harmless { get; set; }
    /// <summary>True while devices are connected for the first time. New picks wait for that, because another device may have them.</summary>
    internal bool Connecting { get; set; }

    /// <summary>The keys for syncing. Only this computer can open them, and only this user can read the folder.</summary>
    internal static SyncVault Vault(string folder)
    {
        Try(() =>
        {
            Directory.CreateDirectory(folder);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        });
        var own = new SyncLock(Machine + System.Environment.UserName);
        return new(folder, own.Close, own.Open);
    }

    /// <summary>Something new is known about an artist. The text is only set when it should also be said.</summary>
    internal event Action<string?>? Learned;
    /// <summary>A problem that is new.</summary>
    internal event Action<string>? Trouble;
    internal event Action? Done;
    internal bool Working => work != null;

    /// <returns>Why it could not be saved, or null.</returns>
    internal static string? Try(Action save)
    {
        try { save(); return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { return "This could not be saved. " + error.Message; }
    }

    // ---- Finding music ----

    /// <summary>Fills what is missing. While it is busy, it looks once more afterwards.</summary>
    internal Task Work()
    {
        if (!Library.HasChoices || Connecting || closing.IsCancellationRequested) return Task.CompletedTask;
        if (work != null) { again = true; return work; }
        return work = Run(closing.Token);
    }

    private async Task Run(CancellationToken c)
    {
        await Task.Yield();
        try
        {
            do
            {
                again = false;
                await Syncing.Before(missing: Library.Day(Days.Today) == null);
                Report(await Task.Run(async () =>
                {
                    var today = await Days.GetToday(c);
                    string? missing = today.Day == null ? today.Problem : await Days.FillMissing(c);
                    if (today.Day == null) return missing;
                    await Days.FillMissedDays(c);
                    await Days.PrepareTomorrow(c);
                    return missing;
                }));
            } while (again);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Report(error is SourceException ? Picker.CannotReach : "Something could not be saved. " + error.Message);
        }
        catch (Exception) { Report($"Something went wrong while finding music. {AppInfo.Name} will try again."); }
        finally { work = null; }
        Done?.Invoke();
    }

    private void Report(string? text)
    {
        if (text == problem) return;
        problem = text;
        if (text != null) Trouble?.Invoke(text);
    }

    /// <summary>The next choices or blocks can meet the same problem, and then it is worth hearing again.</summary>
    internal void Forget() => problem = null;

    internal void Close()
    {
        closing.Cancel();
        turns.Dispose();
        Syncing.Dispose();
    }

    // ---- Artists ----

    internal string? AboutText(Pick pick)
    {
        if (pick.ArtistIds.Count == 0) return null;
        lock (learned) return (Library.Artist(pick.ArtistIds[0]) ?? learned.GetValueOrDefault(pick.ArtistIds[0]))?.Line(pick);
    }

    /// <summary>Two places can want the same thing. It is asked for once.</summary>
    private async Task Once(string key, Func<Task> ask)
    {
        if (!asking.TryGetValue(key, out var busy)) busy = asking[key] = Task.Run(ask);
        try { await busy; }
        finally { asking.Remove(key); }
    }

    internal async Task Learn(IReadOnlyList<Pick> picks)
    {
        try
        {
            foreach (var pick in picks.Where(pick => pick.ArtistIds.Count > 0))
            {
                string id = pick.ArtistIds[0];
                try { await Once("about " + id, async () => { if (await Guide.About(id, closing.Token) is { } about) lock (learned) learned[id] = about; }); }
                catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
                Learned?.Invoke(null);
            }
            // Then their pages elsewhere. This service is slow, so it never holds up the details.
            foreach (var pick in picks)
                foreach (string id in pick.ArtistIds.Take(3))
                {
                    var before = Library.Pages(id)?.Ai;
                    try { await Once("more " + id, () => Guide.More(id, closing.Token)); }
                    catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
                    bool warn = Library.Pages(id)?.Ai is { } now && now != AiLevel.None && now != before && warned.Add($"{pick.Id} {id}");
                    Learned?.Invoke(warn && AiMusic.Label(AiMusic.Of(pick, Library)) is { } warning ? $"{pick.ArtistName}: {warning}." : null);
                }
        }
        catch (OperationCanceledException) { }
    }
}
