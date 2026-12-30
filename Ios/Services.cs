namespace DailyFinds;

/// <summary>Everything the screens work with. Used on the main thread.</summary>
internal sealed class Services
{
    /// <summary>The name in the list of changes.</summary>
    internal const string System = "iPhone";
    private readonly Http http;
    private readonly Dictionary<string, ArtistAbout> learned = [];
    private readonly HashSet<string> warned = [];
    private readonly Dictionary<string, Task> asking = [];
    // iOS can end the app before the first start, so what was chosen until then is kept apart.
    private readonly Library setup;

    internal Services(string folder, HttpMessageHandler? web = null, TimeProvider? time = null, WifiPlaces? places = null, GoogleApp? google = null)
    {
        time ??= TimeProvider.System;
        http = new(web);
        Library = new(folder);
        setup = new(folder + "-setup");
        Genres = GenreCatalogue.Load();
        Countries = CountryCatalogue.Load();
        Guide = new(http, Library, time);
        Days = new(Library, new Picker(new MusicService(http), Genres, Random.Shared, Countries, Guide.Ai), Genres, time);
        Lists = new(Library);
        Previews = new(new PreviewFinder(http, Guide));
        Keeper = new(this);
        turns = new(work => UIApplication.SharedApplication.BeginInvokeOnMainThread(work), () => Editing == 0 || Behind);
        // What Google knows the app by on Apple's devices. While it is not there yet, Google is not offered.
        Syncing = new(Library, Days, Vault(folder), turns.Run, UIDevice.CurrentDevice.Name, time, places, google: google ?? GoogleApp.Of(""));
        // Nobody can find this device until the app is on the screen.
        Syncing.Sleep();
        // iOS ended the app before what was ticked in setup had been gone through.
        Connecting = Library.HasChoices && Syncing.Planned.Count > 0;
    }

    /// <summary>Where the keys for syncing are kept: in the app's own place, and never in a backup.</summary>
    internal static SyncVault Vault(string folder)
    {
        string place = folder + "-keys";
        Directory.CreateDirectory(place);
        NSUrl.FromFilename(place).SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(true), out _);
        return new(place, keys => keys, keys => keys);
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
    /// <summary>How many pages are open that save what they showed. What other devices send waits for them.</summary>
    internal int Editing { get; set; }
    /// <summary>The app was left and its pages have saved, so what comes in may be taken then. They show it when someone comes back.</summary>
    internal bool Behind { get; set; }
    /// <summary>True while devices are connected for the first time. New picks wait for that, because another device may have them.</summary>
    internal bool Connecting { get; private set; }

    internal void Connect(IReadOnlyCollection<SyncWay> ways)
    {
        Connecting = true;
        // When this cannot be saved, it is only forgotten if iOS ends the app.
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
    /// <summary>The app is being left, so pages with changes save them now.</summary>
    internal event Action? Left;
    internal void Leaving() => Left?.Invoke();

    /// <summary>Light or dark was chosen.</summary>
    internal Action<AppearanceMode> Lookout { get; set; } = _ => { };
    /// <summary>The first start is over.</summary>
    internal Action<IReadOnlyList<SyncWay>> Begun { get; set; } = _ => { };
    /// <summary>What the outside world does. Tests put their own here.</summary>
    internal Func<Uri, Task<bool>> OpenAddress { get; set; } = address => UIApplication.SharedApplication.OpenUrlAsync(new NSUrl(address.AbsoluteUri), new UIApplicationOpenUrlOptions());
    internal Func<string?> Copied { get; set; } = () => UIPasteboard.General.String;
    internal Action<string> Speak { get; set; } = Voice.Say;

    // ---- Choices ----

    /// <summary>During setup these are not saved yet, because saving them starts the first day.</summary>
    internal Choices Choices => !Library.HasChoices && setup.HasChoices ? setup.Choices : Library.Choices;

    internal void Change(Choices next)
    {
        if (!Library.HasChoices) setup.SaveChoices(next);
        else { DayNotice.Save(Library, next, TimeProvider.System.GetLocalNow()); Keeper.Plan(); }
    }

    internal void Begin() => DayNotice.Save(Library, Choices, TimeProvider.System.GetLocalNow());

    /// <returns>Why it could not be saved, or null.</returns>
    internal static string? Try(Action save)
    {
        try { save(); return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { return "This could not be saved. " + error.Message; }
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
            catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
            Learned?.Invoke(null);
        }
        // Then their pages elsewhere. This service is slow, so it never holds up the details.
        foreach (var pick in picks)
            foreach (string id in pick.ArtistIds.Take(3))
            {
                var before = Library.Pages(id)?.Ai;
                try { await Once("more " + id, () => Guide.More(id, CancellationToken.None)); }
                catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
                bool warn = Library.Pages(id)?.Ai is { } now && now != AiLevel.None && now != before && warned.Add($"{pick.Id} {id}");
                Learned?.Invoke(warn && AiMusic.Label(AiMusic.Of(pick, Library)) is { } warning ? $"{pick.ArtistName}: {warning}." : null);
            }
    }

    // ---- New versions ----

    internal Version Version { get; } = global::System.Version.TryParse(NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString(), out var found) ? found : new(0, 0, 0);

    internal async Task<GitHubOffer?> CheckUpdate() => GitHubOffer.Ios(await Task.Run(() => http.Json(GitHubOffer.Address, CancellationToken.None)), Version);
}

/// <summary>What VoiceOver says by itself.</summary>
internal static class Voice
{
    private static string last = "";
    private static long at;
    private static bool again;

    static Voice() => UIApplication.Notifications.ObserveAnnouncementDidFinish((_, e) =>
    {
        // When a page closes, VoiceOver can start on its new place and cut this off. Someone who moves on later meant to.
        if (e.WasSuccessful || e.Announcement != last || again || Environment.TickCount64 - at > 900) return;
        again = true;
        Post(last, 0.8);
    });

    internal static void Say(string text)
    {
        // A page and the one over it can both have the same thing to say.
        if (text == last && Environment.TickCount64 - at < 1000) return;
        (last, again) = (text, false);
        // Right after a tap, VoiceOver would still be talking about what was tapped, and drop this.
        Post(text, 0.35);
    }

    private static void Post(string text, double wait)
    {
        at = Environment.TickCount64;
        NSTimer.CreateScheduledTimer(wait, false, _ => { if (text == last) { at = Environment.TickCount64; UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(text)); } });
    }

    /// <summary>Takes VoiceOver somewhere, when what it was on is gone.</summary>
    internal static void Go(NSObject? to) { if (to != null) UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, to); }
}
