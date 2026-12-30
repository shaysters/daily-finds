using AVFoundation;

namespace DailyFinds;

internal enum PreviewEnd { Playing, Stopped, None, Unreachable, Busy }

/// <summary>Plays one short preview at a time, and gives other sound its place back afterwards.</summary>
internal sealed class Previews
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 20 * 1024 * 1024 };
    private readonly PreviewFinder finder;
    private AVAudioPlayer? player;
    private CancellationTokenSource? finding;
    private bool holding;

    internal Previews(PreviewFinder finder)
    {
        this.finder = finder;
        Get = (address, c) => Client.GetByteArrayAsync(address, c);
        // A call, an alarm or another app takes the sound.
        AVAudioSession.Notifications.ObserveInterruption((_, e) => { if (e.InterruptionType == AVAudioSessionInterruptionType.Began) UIApplication.SharedApplication.InvokeOnMainThread(Stop); });
        // Without this, pulling out headphones would send the music to the speaker.
        AVAudioSession.Notifications.ObserveRouteChange((_, e) => { if (e.Reason == AVAudioSessionRouteChangeReason.OldDeviceUnavailable) UIApplication.SharedApplication.InvokeOnMainThread(Stop); });
    }

    /// <summary>The pick that is playing or being looked for.</summary>
    internal string? Id { get; private set; }
    internal string Title { get; private set; } = "";
    /// <summary>Set for a whole song, which can take many minutes.</summary>
    internal bool Whole { get; private set; }
    /// <summary>For tests, which must be silent and stay offline.</summary>
    internal float Volume { get; set; } = 1;
    internal Func<Uri, CancellationToken, Task<byte[]>> Get { get; set; }
    internal event Action? Changed;
    internal event Action? Failed;

    internal async Task<PreviewEnd> Play(Pick pick, LyricsChoice lyrics)
    {
        Stop();
        var search = finding = new();
        Id = pick.Id;
        Whole = pick.Free != null;
        Changed?.Invoke();
        try
        {
            var hit = await Task.Run(() => finder.Find(pick, lyrics, search.Token));
            if (search.IsCancellationRequested) return PreviewEnd.Stopped;
            if (hit == null) { Stop(); return PreviewEnd.None; }
            byte[] sound = await Get(hit.Audio, search.Token);
            if (search.IsCancellationRequested) return PreviewEnd.Stopped;
            var session = AVAudioSession.SharedInstance();
            session.SetCategory(AVAudioSessionCategory.Playback);
            if (session.SetActive(true) != null) { Stop(); return PreviewEnd.Busy; }
            holding = true;
            var next = AVAudioPlayer.FromData(NSData.FromArray(sound), out var error);
            if (next == null || error != null) { Stop(); return PreviewEnd.Unreachable; }
            player = next;
            next.Volume = Volume;
            next.FinishedPlaying += (_, _) => { if (player == next) Stop(); };
            next.DecoderError += (_, _) => { if (player != next) return; Stop(); Failed?.Invoke(); };
            if (!next.Play()) { Stop(); return PreviewEnd.Unreachable; }
            Title = hit.Title;
            Changed?.Invoke();
            return PreviewEnd.Playing;
        }
        catch (Exception) when (search.IsCancellationRequested) { return PreviewEnd.Stopped; }
        catch (Exception) { Stop(); return PreviewEnd.Unreachable; }
    }

    internal void Stop()
    {
        finding?.Cancel();
        finding = null;
        if (player is { } old) { player = null; old.Stop(); }
        if (holding) AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation);
        holding = false;
        if (Id == null) return;
        Id = null;
        Whole = false;
        Title = "";
        Changed?.Invoke();
    }
}
