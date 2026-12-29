using Android.Media;

namespace DailyFinds;

internal enum PreviewEnd { Playing, Stopped, None, Unreachable, Busy }

/// <summary>Plays one short preview at a time, and gives other sound its place back afterwards.</summary>
internal sealed class Previews(Context context, PreviewFinder finder)
{
    private const int MostBytes = 20 * 1024 * 1024;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = MostBytes };
    private readonly AudioManager audio = (AudioManager)context.GetSystemService(Context.AudioService)!;
    private MediaPlayer? player;
    private AudioFocusRequestClass? focus;
    private CancellationTokenSource? finding;
    private string? file;
    private Unplugged? unplugged;

    /// <summary>The pick that is playing or being looked for.</summary>
    internal string? Id { get; private set; }
    internal string Title { get; private set; } = "";
    /// <summary>Set for a whole song, which can take many minutes.</summary>
    internal bool Whole { get; private set; }
    internal event Action? Changed;
    internal event Action? Failed;

    internal async Task<PreviewEnd> Play(Pick pick, LyricsChoice lyrics)
    {
        Stop();
        var search = finding = new();
        Id = pick.Id;
        Whole = pick.Free != null;
        Changed?.Invoke();
        string? path = null;
        try
        {
            var hit = await Task.Run(() => finder.Find(pick, lyrics, search.Token));
            if (search.IsCancellationRequested) return PreviewEnd.Stopped;
            if (hit == null) { Stop(); return PreviewEnd.None; }
            byte[] sound = await Client.GetByteArrayAsync(hit.Audio, search.Token);
            path = Path.Combine(context.CacheDir!.AbsolutePath, Guid.NewGuid().ToString("N"));
            await File.WriteAllBytesAsync(path, sound, search.Token);
            if (search.IsCancellationRequested || !MainApp.OnScreen) { Delete(path); if (finding == search) Stop(); return PreviewEnd.Stopped; }
            Title = hit.Title;
            if (!Start(file = path)) { Stop(); return PreviewEnd.Busy; }
            Changed?.Invoke();
            return PreviewEnd.Playing;
        }
        catch (Exception) when (search.IsCancellationRequested) { if (path != null) Delete(path); return PreviewEnd.Stopped; }
        catch (Exception) { if (path != null) Delete(path); Stop(); return PreviewEnd.Unreachable; }
    }

    /// <returns>False when the sound is taken, for example by a call.</returns>
    private bool Start(string path)
    {
        var kind = new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!;
        focus = new AudioFocusRequestClass.Builder(AudioFocus.GainTransient).SetAudioAttributes(kind)!.SetOnAudioFocusChangeListener(new Listener(this))!.Build()!;
        if (audio.RequestAudioFocus(focus) != AudioFocusRequest.Granted) return false;
        context.RegisterReceiver(unplugged = new(this), new IntentFilter(AudioManager.ActionAudioBecomingNoisy));
        var next = player = new MediaPlayer();
        next.SetAudioAttributes(kind);
        next.Completion += (_, _) => { if (player == next) Stop(); };
        next.Error += (_, e) => { e.Handled = true; if (player != next) return; Stop(); Failed?.Invoke(); };
        next.SetDataSource(path);
        next.Prepared += (_, _) => { if (player == next) next.Start(); };
        next.PrepareAsync();
        return true;
    }

    internal void Stop()
    {
        finding?.Cancel();
        finding = null;
        if (player is { } old) { player = null; old.Release(); }
        if (focus != null) audio.AbandonAudioFocusRequest(focus);
        focus = null;
        if (unplugged != null) context.UnregisterReceiver(unplugged);
        unplugged = null;
        if (file != null) Delete(file);
        file = null;
        if (Id == null) return;
        Id = null;
        Whole = false;
        Title = "";
        Changed?.Invoke();
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* Android clears this folder. */ }
    }

    /// <summary>Without this, pulling out headphones would send the music to the speaker.</summary>
    private sealed class Unplugged(Previews owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent) => owner.Stop();
    }

    private sealed class Listener(Previews owner) : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
    {
        // Speech that only wants the music quieter is left to Android.
        public void OnAudioFocusChange(AudioFocus change) { if (change is AudioFocus.Loss or AudioFocus.LossTransient) owner.Stop(); }
    }
}
