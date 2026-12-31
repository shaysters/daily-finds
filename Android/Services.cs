namespace DailyFinds;

internal sealed class Services
{
    private readonly Context context;
    private readonly Http http = new();
    private readonly Dictionary<string, ArtistAbout> learned = [];
    private readonly HashSet<string> warned = [];
    private readonly Dictionary<string, Task> asking = [];
    // Android can end the app before the first start, so what was chosen until then is kept apart.
    private readonly Library setup;

    internal Services(Context context, string folder)
    {
        this.context = context;
        Library = new(folder);
        setup = new(folder + "-setup");
        Genres = GenreCatalogue.Load();
        Countries = CountryCatalogue.Load();
        Guide = new(http, Library, TimeProvider.System);
        Days = new(Library, new Picker(new MusicService(http), Genres, Random.Shared, Countries, Guide.Ai), Genres, TimeProvider.System);
        Lists = new(Library);
        Previews = new(context, new PreviewFinder(http, Guide));
        Keeper = new(context, this);
        var main = new Handler(Looper.MainLooper!);
        turns = new(work => main.Post(work), () => Screen.Editing == 0 || !MainApp.OnScreen);
        // Only this app can read this place, and Android never copies it anywhere else.
        var vault = new SyncVault(context.NoBackupFilesDir!.AbsolutePath, keys => keys, keys => keys);
        string name = Android.Provider.Settings.Global.GetString(context.ContentResolver, "device_name") is { Length: > 0 } own ? own : Build.Model ?? "Android";
        Syncing = new(Library, Days, vault, turns.Run, name, TimeProvider.System, phone: new GooglePhone(context), codes: CodeSync.Service);
        // Nobody can find this phone until the app is on the screen.
        Syncing.Sleep();
        Syncing.Received += _ => Keeper.Plan();
        // Android ended the app before what was ticked in setup had been gone through.
        Connecting = Library.HasChoices && Syncing.Planned.Count > 0;
    }

    internal Library Library { get; }
    internal GenreCatalogue Genres { get; }
    internal CountryCatalogue Countries { get; }
    internal ArtistGuide Guide { get; }
    internal DayService Days { get; }
    internal PickLists Lists { get; }
    internal Previews Previews { get; }
    internal Keeper Keeper { get; }
    internal Syncing Syncing { get; }
    private readonly WindowTurns turns;
    /// <summary>True while devices are connected for the first time. New picks wait for that, because another device may have them.</summary>
    internal bool Connecting { get; private set; }

    internal void Connect(IReadOnlyCollection<SyncWay> ways)
    {
        Connecting = true;
        // When this cannot be saved, it is only forgotten if Android ends the app.
        Try(() => Syncing.Plan(ways));
        _ = Syncing.Start();
    }

    /// <summary>All of it was gone through, or left.</summary>
    internal void Connected()
    {
        Connecting = false;
        Try(() => Syncing.Plan([]));
        _ = Keeper.Work();
    }

    /// <summary>What was learned about an artist, or a warning, may change what is on screen. The text is only set when it should also be said.</summary>
    internal event Action<string?>? Learned;

    // ---- Choices ----

    /// <summary>During setup these are not saved yet, because saving them starts the first day.</summary>
    internal Choices Choices => !Library.HasChoices && setup.HasChoices ? setup.Choices : Library.Choices;

    internal void Change(Choices next)
    {
        if (!Library.HasChoices) { setup.SaveChoices(next); return; }
        DayNotice.Save(Library, next, TimeProvider.System.GetLocalNow());
        Keeper.Plan();
    }

    internal void Begin()
    {
        DayNotice.Save(Library, Choices, TimeProvider.System.GetLocalNow());
        Keeper.Plan();
    }

    /// <returns>Why it could not be saved, or null.</returns>
    internal static string? Try(Action save)
    {
        try { save(); return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Throwable) { return "This could not be saved. " + error.Message; }
    }

    // ---- Artists ----

    private ArtistAbout? Known(string id) { lock (learned) return learned.GetValueOrDefault(id); }

    internal string? AboutText(Pick pick) => pick.ArtistIds.Count > 0 && (Library.Artist(pick.ArtistIds[0]) ?? Known(pick.ArtistIds[0])) is { } about
        ? about.Line(pick) : null;

    /// <summary>Two screens can want the same thing. It is asked for once.</summary>
    private async Task Once(string key, Func<Task> ask)
    {
        if (!asking.TryGetValue(key, out var busy)) busy = asking[key] = Task.Run(ask);
        try { await busy; }
        finally { asking.Remove(key); }
    }

    /// <summary>Call on the main thread.</summary>
    internal async Task Learn(IReadOnlyList<Pick> picks)
    {
        foreach (var pick in picks.Where(pick => pick.ArtistIds.Count > 0))
        {
            string id = pick.ArtistIds[0];
            try
            {
                await Once("about " + id, async () => { if (await Guide.About(id, CancellationToken.None) is { } found) lock (learned) learned[id] = found; });
            }
            catch (Exception error) when (error is SourceException or IOException or InvalidDataException) { continue; }
            Learned?.Invoke(null);
        }
        // Then their pages elsewhere. This service is slow, so it never holds up the details.
        foreach (var pick in picks)
            foreach (string id in pick.ArtistIds.Take(3))
            {
                var before = Library.Pages(id)?.Ai;
                try { await Once("more " + id, () => Guide.More(id, CancellationToken.None)); }
                catch (Exception error) when (error is SourceException or IOException or InvalidDataException) { continue; }
                bool warn = Library.Pages(id)?.Ai is { } now && now != AiLevel.None && now != before && warned.Add($"{pick.Id} {id}");
                Learned?.Invoke(warn && AiMusic.Label(AiMusic.Of(pick, Library)) is { } warning ? $"{pick.ArtistName}: {warning}." : null);
            }
    }

    // ---- New versions ----

    internal Version Version => Version.Parse(context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!.VersionName!);

    internal async Task<GitHubOffer?> CheckUpdate() => GitHubOffer.Android(await Task.Run(() => http.Json(GitHubOffer.Address, CancellationToken.None)), Version);
}
