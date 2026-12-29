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

    internal Services(string folder, HttpMessageHandler? web = null, TimeProvider? time = null)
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
    }

    internal Library Library { get; }
    internal GenreCatalogue Genres { get; }
    internal CountryCatalogue Countries { get; }
    internal ArtistGuide Guide { get; }
    internal DayService Days { get; }
    internal PickLists Lists { get; }
    internal Previews Previews { get; }
    internal Keeper Keeper { get; }

    /// <summary>What was learned about an artist, or a warning, may change what is on screen. The text is only set when it should also be said.</summary>
    internal event Action<string?>? Learned;
    /// <summary>The app is being left, so pages with changes save them now.</summary>
    internal event Action? Left;
    internal void Leaving() => Left?.Invoke();

    /// <summary>Light or dark was chosen.</summary>
    internal Action<AppearanceMode> Lookout { get; set; } = _ => { };
    /// <summary>The first start is over.</summary>
    internal Action Begun { get; set; } = () => { };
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
    internal static void Say(string text) =>
        // Right after a tap, VoiceOver would still be talking about what was tapped, and drop this.
        NSTimer.CreateScheduledTimer(0.35, false, _ => UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(text)));

    /// <summary>Takes VoiceOver somewhere, when what it was on is gone.</summary>
    internal static void Go(NSObject? to) { if (to != null) UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, to); }
}
