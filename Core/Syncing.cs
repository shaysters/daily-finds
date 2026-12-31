using System.Net.Sockets;

namespace DailyFinds;

/// <summary>Runs work where the windows run.</summary>
/// <param name="whenFree">Waits until no other window of the app is open, because that could still save what it showed.</param>
public delegate Task OnWindow(Action work, bool whenFree);

public enum SyncWay { Google, Dropbox, Wifi, Code }

/// <summary>Every way of syncing that the user turned on, side by side. What comes in one way goes out the others.</summary>
public sealed class Syncing : ISyncData, IDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2), Often = TimeSpan.FromMinutes(5), JustNow = TimeSpan.FromSeconds(30), MostWait = TimeSpan.FromSeconds(8),
        // Our own service is free up to so many questions a day, for everyone together.
        CodeRest = TimeSpan.FromMinutes(14);
    private readonly Library library;
    private readonly Sync sync;
    private readonly SyncVault vault;
    private readonly OnWindow window;
    private readonly TimeProvider time;
    private readonly SemaphoreSlim turn = new(1);
    private readonly CancellationTokenSource closing = new();
    private readonly ITimer soon;
    private readonly Dictionary<Guid, DateTimeOffset> met = [];
    private bool started, linking;
    private volatile bool asleep;
    private int changes, came, taking = -1;
    /// <summary>How many of the changes each way has sent.</summary>
    private readonly int[] sent = new int[Enum.GetValues<SyncWay>().Length];
    private DateTimeOffset? codeTried;
    private Task? waiting;
    private long lastAt;

    public WifiSync Wifi { get; }
    public DropboxSync Dropbox { get; }
    public GoogleSync Google { get; }
    public CodeSync Code { get; }
    /// <summary>Whether something was changed here that has not been sent yet.</summary>
    public bool Waiting => Waits(SyncWay.Wifi) || Dropbox.Connected && Waits(SyncWay.Dropbox) || Google.Connected && Google.Available && Waits(SyncWay.Google) || Code.Connected && Code.Available && Waits(SyncWay.Code);
    private bool Waits(SyncWay way) => Volatile.Read(ref changes) != Volatile.Read(ref sent[(int)way]);
    public IReadOnlyList<SyncPeer> Peers => vault.Ways.Peers;
    public bool Any => vault.Ways.Any;
    /// <summary>What was ticked in setup, until someone has gone through it. A phone can end the app before that.</summary>
    public IReadOnlyList<SyncWay> Planned => vault.Ways.Planned ?? [];
    public void Plan(IReadOnlyCollection<SyncWay> ways) => vault.Change(now => now with { Planned = ways.Count == 0 ? null : [.. ways] });
    public DateTimeOffset? DropboxAt { get; private set; }
    public DateTimeOffset? GoogleAt { get; private set; }
    public DateTimeOffset? CodeAt { get; private set; }
    public string? WifiProblem { get; private set; }
    public string? DropboxProblem { get; private set; }
    public string? GoogleProblem { get; private set; }
    public string? CodeProblem { get; private set; }

    /// <summary>Something came in. True when today's picks changed. Raised where the windows run.</summary>
    public event Action<bool>? Received;
    /// <summary>What the window for syncing shows is different now. Raised on any thread.</summary>
    public event Action? Told;

    public Syncing(Library library, DayService days, SyncVault vault, OnWindow window, string name, TimeProvider time, WifiPlaces? places = null, HttpMessageHandler? web = null, GoogleApp? google = null, IGooglePhone? phone = null, Uri? codes = null)
    {
        (this.library, this.vault, this.window, this.time) = (library, vault, window, time);
        sync = new(library, days);
        Wifi = new(vault, this, name, places);
        Dropbox = new(vault, this, web);
        Google = new(vault, this, google, web, phone);
        Code = new(vault, this, codes, web);
        Wifi.Synced += id =>
        {
            bool first;
            lock (met) { first = !met.ContainsKey(id); met[id] = time.GetUtcNow(); }
            WifiProblem = null;
            // While it was being connected, it did not count as one more way yet.
            if (first && Peers.Count > 1) Soon();
            Told?.Invoke();
        };
        soon = time.CreateTimer(_ => _ = Now(false), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        // What comes in is not a change of this device.
        library.Changed += () => { if (Volatile.Read(ref taking) != Environment.CurrentManagedThreadId) Soon(); };
    }

    private TimeSpan Again => asleep ? Timeout.InfiniteTimeSpan : Often;

    private void Soon()
    {
        if (!started || !Any) return;
        Interlocked.Increment(ref changes);
        try { soon.Change(Pause, Again); } catch (ObjectDisposedException) { }
    }

    /// <summary>The first time after the app opened, and from then on every few minutes and after each change.</summary>
    public async Task Start()
    {
        started = true;
        soon.Change(Again, Again);
        if (!Any && Code.OldWorks) _ = Now(true);
        if (!Any) return;
        await Now(false).ConfigureAwait(false);
        // Looking everywhere takes longer, and nothing has to wait for it.
        if (Peers.Any(peer => Met(peer.Id) == null)) _ = Now(true);
    }

    /// <summary>Someone comes back to the app, and may have changed something on another device meanwhile.</summary>
    public Task Wake()
    {
        if (asleep)
        {
            asleep = false;
            if (started) soon.Change(Often, Often);
            // A problem with it is told when syncing is tried.
            try { Wifi.Wake(); } catch (IOException) { }
        }
        Volatile.Write(ref came, 1);
        return started && Any && time.GetUtcNow().UtcTicks - Volatile.Read(ref lastAt) > JustNow.Ticks ? Now(false) : Task.CompletedTask;
    }

    /// <summary>For a phone, which stops an app that is left. What still has to go out can, but nobody finds this device until it wakes.</summary>
    public void Sleep()
    {
        asleep = true;
        try { soon.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { }
        Wifi.Sleep();
    }

    /// <summary>Another device may have today's picks already, so it is asked before new ones are looked for. That never takes long.</summary>
    public async Task Before(bool missing)
    {
        if (missing) Volatile.Write(ref came, 1);
        var asking = !started ? Start() : missing ? Now(false) : Task.CompletedTask;
        if (missing && Any) await Task.WhenAny(asking, Task.Delay(MostWait, time)).ConfigureAwait(false);
    }

    public DateTimeOffset? Met(Guid id) { lock (met) return met.TryGetValue(id, out var at) ? at : null; }

    /// <summary>Syncs in every way that is on. Problems are kept to be shown, and one way never stops another.</summary>
    /// <param name="thorough">Looks everywhere on the network, for when someone is waiting for it.</param>
    public Task Now(bool thorough)
    {
        Volatile.Write(ref lastAt, time.GetUtcNow().UtcTicks);
        if (thorough) return Run(true);
        // An open window can hold one up for hours. One more that waits is enough, because it sends everything there is by then.
        lock (met) return waiting ??= Task.Run(() => Run(false));
    }

    private async Task Run(bool thorough)
    {
        try
        {
            await turn.WaitAsync(closing.Token).ConfigureAwait(false);
            try
            {
                if (!thorough) lock (met) waiting = null;
                // The list of what was removed got lost. It starts again, and nothing is taken away.
                if (Any && !On) await Problem(() => Begin(joining: true)).ConfigureAwait(false);
                // At the same time, because a device that is off takes seconds to give up on.
                await Task.WhenAll(ByWifi(thorough), ByDropbox(), ByGoogle(), ByCode(Interlocked.Exchange(ref came, 0) == 1 || thorough)).ConfigureAwait(false);
            }
            finally { turn.Release(); }
            Told?.Invoke();
        }
        catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task ByWifi(bool thorough)
    {
        int before = Volatile.Read(ref changes);
        if (vault.Ways.Peers.Length > 0) WifiProblem = await Problem(() => Wifi.SyncAll(thorough, closing.Token)).ConfigureAwait(false);
        // Devices that are off get it when they come back, so nothing waits for them.
        Volatile.Write(ref sent[(int)SyncWay.Wifi], before);
    }

    private async Task ByDropbox()
    {
        if (vault.Ways.Dropbox == null) return;
        DropboxProblem = await Send(SyncWay.Dropbox, () => Dropbox.Sync(closing.Token)).ConfigureAwait(false);
        if (DropboxProblem == null) DropboxAt = time.GetUtcNow();
    }

    private async Task ByGoogle()
    {
        if (vault.Ways.Google == null) return;
        GoogleProblem = await Send(SyncWay.Google, () => Google.Sync(closing.Token)).ConfigureAwait(false);
        if (GoogleProblem == null) GoogleAt = time.GetUtcNow();
    }

    /// <param name="look">Someone may be waiting for what other devices sent.</param>
    private async Task ByCode(bool look)
    {
        if (!Code.Connected && !Code.OldWorks || !look && !Waits(SyncWay.Code) && time.GetUtcNow() - codeTried < CodeRest) return;
        codeTried = time.GetUtcNow();
        string? problem = await Send(SyncWay.Code, async () =>
        {
            try { await Code.Sync(closing.Token).ConfigureAwait(false); }
            catch (CodeException error) when (error.Offline) { codeTried = null; throw; }
        }).ConfigureAwait(false);
        // Without a code there was only an old one to stop, and that is no problem of the user.
        if (!Code.Connected) return;
        CodeProblem = problem;
        if (problem == null) CodeAt = time.GetUtcNow();
    }

    /// <summary>Remembers what this way has sent. What only the user can solve is not tried again and again.</summary>
    private Task<string?> Send(SyncWay way, Func<Task> work)
    {
        int before = Volatile.Read(ref changes);
        return Problem(async () =>
        {
            try { await work().ConfigureAwait(false); }
            catch (Exception error) when (error is not (CodeException { Lasting: true } or DropboxException { Ended: true } or GoogleException { Ended: true } or UnreadableCopyException or SyncTooNewException)) { before = Volatile.Read(ref sent[(int)way]); throw; }
            finally { Volatile.Write(ref sent[(int)way], before); }
        });
    }

    private async Task<string?> Problem(Func<Task> work)
    {
        try { await work().ConfigureAwait(false); return null; }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { throw; }
        catch (CodeException error) when (error.Again) { return error.Message + " " + Words.Of("Daily Finds will try again."); }
        catch (Exception error) { return Explain(error); }
    }

    /// <summary>Connects with the code from Dropbox.</summary>
    public async Task ConnectDropbox(string code, CancellationToken c)
    {
        await turn.WaitAsync(c).ConfigureAwait(false);
        linking = true;
        int before = Volatile.Read(ref changes);
        try { await Dropbox.Connect(code, c).ConfigureAwait(false); DropboxAt = time.GetUtcNow(); DropboxProblem = null; Volatile.Write(ref sent[(int)SyncWay.Dropbox], before); }
        finally { linking = false; turn.Release(); }
        Told?.Invoke();
    }

    public async Task DisconnectDropbox(CancellationToken c)
    {
        await turn.WaitAsync(c).ConfigureAwait(false);
        try { await Dropbox.Disconnect(c).ConfigureAwait(false); (DropboxAt, DropboxProblem) = (null, null); await EndIfLast().ConfigureAwait(false); }
        finally { turn.Release(); }
        Told?.Invoke();
    }

    /// <summary>Opens Google in the browser or the phone's own box, and connects when the user allowed it there.</summary>
    public async Task ConnectGoogle(Action<Uri> open, CancellationToken c)
    {
        // Someone can take minutes in the browser, and the other ways go on meanwhile.
        string refresh = await Google.SignIn(open, c).ConfigureAwait(false);
        await turn.WaitAsync(c).ConfigureAwait(false);
        linking = true;
        int before = Volatile.Read(ref changes);
        try { await Google.Connect(refresh, c).ConfigureAwait(false); GoogleAt = time.GetUtcNow(); GoogleProblem = null; Volatile.Write(ref sent[(int)SyncWay.Google], before); }
        finally { linking = false; turn.Release(); }
        Told?.Invoke();
    }

    public async Task DisconnectGoogle(CancellationToken c)
    {
        await turn.WaitAsync(c).ConfigureAwait(false);
        try { Google.Disconnect(); (GoogleAt, GoogleProblem) = (null, null); await EndIfLast().ConfigureAwait(false); }
        finally { turn.Release(); }
        Told?.Invoke();
    }

    /// <summary>Makes a code to type on other devices.</summary>
    public Task MakeCode(CancellationToken c) => ByCode(async cancel => { await Code.Make(cancel).ConfigureAwait(false); return null; }, c);
    /// <summary>Connects with the code of another device.</summary>
    public Task TypeCode(string text, CancellationToken c) => ByCode(cancel => Code.Join(text, cancel), c);
    /// <returns>Whether the old code could be stopped.</returns>
    public async Task<OldCode> ChangeCode(CancellationToken c)
    {
        var old = OldCode.Stopped;
        await ByCode(async cancel => { old = await Code.Change(cancel).ConfigureAwait(false); return null; }, c).ConfigureAwait(false);
        return old;
    }

    /// <param name="work">Gives why something could not be sent yet, although the code is connected.</param>
    private async Task ByCode(Func<CancellationToken, Task<Exception?>> work, CancellationToken c)
    {
        await turn.WaitAsync(c).ConfigureAwait(false);
        linking = !Code.Connected;
        int before = Volatile.Read(ref changes);
        try
        {
            var trouble = await work(c).ConfigureAwait(false);
            codeTried = time.GetUtcNow();
            CodeProblem = trouble == null ? null : await Problem(() => Task.FromException(trouble)).ConfigureAwait(false);
            if (trouble == null) { CodeAt = codeTried; Volatile.Write(ref sent[(int)SyncWay.Code], before); }
            else Soon();
        }
        // Also when it did not work, because the code can have turned out to be an old one.
        finally { linking = false; turn.Release(); Told?.Invoke(); }
    }

    public async Task DisconnectCode(bool delete, CancellationToken c)
    {
        await turn.WaitAsync(c).ConfigureAwait(false);
        try { await Code.Disconnect(delete, c).ConfigureAwait(false); (CodeAt, CodeProblem) = (null, null); await EndIfLast().ConfigureAwait(false); }
        finally { turn.Release(); }
        Told?.Invoke();
    }

    public async Task Forget(Guid id, CancellationToken c)
    {
        await turn.WaitAsync(c).ConfigureAwait(false);
        try { Wifi.Forget(id); WifiProblem = null; await EndIfLast().ConfigureAwait(false); }
        finally { turn.Release(); }
        Told?.Invoke();
    }

    private Task EndIfLast() => Any ? Task.CompletedTask : End();

    public static string Explain(Exception error) => error switch
    {
        IOException { InnerException: SocketException } => Words.Of("The other device could not be reached, or the connection broke."),
        CodeException { Again: true } => error.Message + " " + Words.Of("Try again in a minute."),
        SyncTooNewException or SyncNotFoundException or DropboxException or GoogleException or CodeException or InvalidDataException or IOException and not EndOfStreamException { InnerException: null } => error.Message,
        UnreadableCopyException => Words.Of("The copy for your sync code could not be read, so it was left as it is. Choose Make a new code to start with a new copy."),
        SyncRefusedException => Words.Of("The number was not right. Each number works once, so show a new one on the other device and type that."),
        HttpRequestException or TaskCanceledException => Words.Of("Dropbox could not be reached. Check your internet connection."),
        SocketException or IOException or TimeoutException or OperationCanceledException => Words.Of("The other device could not be reached, or the connection broke."),
        UnauthorizedAccessException => Words.Of("Something could not be saved.") + " " + error.Message,
        _ => Words.Of("Something went wrong while syncing. Nothing was lost.")
    };

    // ---- What the ways of syncing use ----

    public bool On => sync.On;

    public async Task<bool> Begin(bool joining)
    {
        bool began = false;
        await window(() => { began = !sync.On; if (began) sync.TurnOn(joining); }, true).ConfigureAwait(false);
        return began;
    }

    public Task End() => window(sync.TurnOff, false);

    public async Task<byte[]> Export()
    {
        byte[] made = [];
        await window(() => made = sync.Export(), false).ConfigureAwait(false);
        return made;
    }

    public Task Import(Func<byte[]> received) => window(() => Take([received()], ofDevice: true), true);

    private void Take(IReadOnlyList<byte[]> received, bool ofDevice = false)
    {
        var before = (library.Finds, library.Blocks, library.Choices, library.Days);
        var ready = library.Prepared;
        int active = library.ActiveDates.Count();
        bool today;
        Volatile.Write(ref taking, Environment.CurrentManagedThreadId);
        try { today = sync.Import(received); }
        finally { Volatile.Write(ref taking, -1); }
        bool fresh = before != (library.Finds, library.Blocks, library.Choices, library.Days);
        // It goes on to the others.
        if ((fresh || active != library.ActiveDates.Count() || !ReferenceEquals(ready, library.Prepared)) && Others(ofDevice)) Soon();
        // Nothing new must not make a window show everything again.
        if (fresh) Received?.Invoke(today);
    }

    /// <summary>Whether there is a way besides the one that something just came in by.</summary>
    private bool Others(bool ofDevice)
    {
        int clouds = (Dropbox.Connected ? 1 : 0) + (Google.Connected ? 1 : 0) + (Code.Connected ? 1 : 0);
        return ofDevice ? clouds > 0 || Peers.Count > 1 : Peers.Count + clouds + (linking ? 1 : 0) > 1;
    }

    public async Task<byte[]?> Merge(IReadOnlyList<byte[]> others, byte[]? own)
    {
        byte[]? next = null;
        await window(() => { if (others.Count > 0) Take(others); next = own == null ? sync.Export() : sync.Shared(own); }, others.Count > 0).ConfigureAwait(false);
        return next;
    }

    public async Task<byte[]?> Merge(byte[] copy)
    {
        byte[]? next = null;
        Sync.Look(copy);
        await window(() => { Take([copy]); next = sync.Shared(copy); }, true).ConfigureAwait(false);
        return next;
    }

    public void Dispose()
    {
        closing.Cancel();
        soon.Dispose();
        Wifi.Dispose();
        Dropbox.Dispose();
        Google.Dispose();
        Code.Dispose();
    }
}
