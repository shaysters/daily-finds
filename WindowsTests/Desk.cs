namespace DailyFinds;

/// <summary>The main window with stand-ins for everything outside it. Never shown, never online, never makes a sound.</summary>
internal sealed class Desk : IDisposable
{
    internal static readonly GenreCatalogue Genres = new([new("g1", "dream pop", "Rock", [], 100, null), new("g2", "samba", "Brazilian", [], 100, null), new("g3", "jazz", "Jazz", [], 100, null), new("g4", "polka", "Folk", [], 100, null)]);
    internal readonly TempLibrary Saved = new();
    internal readonly FastClock Clock = new();
    internal readonly FakeMusic Music = FakeMusic.Endless();
    internal readonly SilentPlayer Player = new();
    internal readonly FakeUpdates Updates = new();
    internal readonly List<Uri> Opened = [];
    internal string? Copied, RunEntry;
    internal string Pasted = "";
    internal bool Keeps = true;
    internal Func<Task<IReadOnlyList<Pick>>> Start = () => Task.FromResult<IReadOnlyList<Pick>>([]);
    internal PreviewHit? Preview = new(new("https://example.com/a.mp3"), "Some Song", "Artist");
    internal Task<PreviewHit?>? Waiting;
    internal Func<string, Task> Learned = _ => Task.CompletedTask;
    internal DayService Days { get; }
    internal MainForm Form { get; }
    internal Library Library => Saved.Library;

    internal Desk(Action<Desk>? before = null)
    {
        before?.Invoke(this);
        Days = new(Library, new Picker(Music, Genres, new Random(1)), Genres, Clock);
        Form = new(new(Library, Genres, new([new("GH", "Ghana", "Africa", ["aka"], 670)]), Days, (_, _, _) => Waiting ?? Task.FromResult<PreviewHit?>(Preview), Player, new Startup(() => RunEntry, value => RunEntry = value), Clock, Updates, Opened.Add, text => Copied = text, () => Pasted, About, (_, _, _) => Start(), (id, c) => Learned(id)))
        {
            Ask = _ => throw new InvalidOperationException("Unexpected question"), AskNote = (_, _) => "", AskBlock = _ => null, AskClosing = () => throw new InvalidOperationException("Unexpected question about closing")
        };
    }

    internal static DayPicks Day(int day = 27, params Pick[] picks) => new(new(2026, 12, day), false, [PickKind.Song, PickKind.Artist, PickKind.Album],
        picks.Length > 0 ? picks : [TempLibrary.Pick(id: "s" + day), TempLibrary.Pick(PickKind.Artist, "a" + day, "Someone", "Someone"), TempLibrary.Pick(PickKind.Album, "l" + day, "Record", "Band")],
        TempLibrary.Pick(PickKind.Album, "o" + day, "Old One", "Old Band"), true);

    private Task<ArtistAbout?> About(string id, CancellationToken c)
    {
        ArtistAbout about = new(id, "Group", "Ghana", 1979, null, "A band.", new(2026, 12, 27));
        if (Keeps) Library.SaveArtist(about);
        return Task.FromResult<ArtistAbout?>(about);
    }

    internal void Go(string time) => Clock.Set(DateTimeOffset.Parse(time + "Z"));

    public void Dispose() { Form.Dispose(); Saved.Dispose(); }
}

internal sealed class SilentPlayer : IPreviewPlayer
{
    internal readonly List<Uri> Played = [];
    public bool Playing { get; private set; }
    public event Action<bool>? Stopped;
    public Task Play(Uri audio, CancellationToken c) { Played.Add(audio); Playing = true; return Task.CompletedTask; }
    public void Stop() => End(true);
    internal void End(bool worked) { if (!Playing) return; Playing = false; Stopped?.Invoke(worked); }
    public void Dispose() { }
}
