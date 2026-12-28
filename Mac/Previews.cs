using AVFoundation;

namespace DailyFinds;

internal enum PreviewEnd { Playing, Stopped, None, Unreachable }

/// <summary>Plays one short preview at a time.</summary>
internal sealed class Previews(PreviewFinder finder)
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 20 * 1024 * 1024 };
    private AVAudioPlayer? player;
    private CancellationTokenSource? finding;

    /// <summary>The pick that is playing or being looked for.</summary>
    internal string? Id { get; private set; }
    internal string Title { get; private set; } = "";
    /// <summary>For tests, which must be silent.</summary>
    internal float Volume { get; set; } = 1;
    internal event Action? Changed;

    internal async Task<PreviewEnd> Play(Pick pick, LyricsChoice lyrics)
    {
        Stop();
        var search = finding = new();
        Id = pick.Id;
        Changed?.Invoke();
        try
        {
            var hit = await Task.Run(() => finder.Find(pick, lyrics, search.Token));
            if (search.IsCancellationRequested) return PreviewEnd.Stopped;
            if (hit == null) { Stop(); return PreviewEnd.None; }
            byte[] sound = await Client.GetByteArrayAsync(hit.Audio, search.Token);
            if (search.IsCancellationRequested) return PreviewEnd.Stopped;
            var next = AVAudioPlayer.FromData(NSData.FromArray(sound), out var error);
            if (next == null || error != null) { Stop(); return PreviewEnd.Unreachable; }
            player = next;
            next.Volume = Volume;
            next.FinishedPlaying += (_, _) => { if (player == next) Stop(); };
            next.DecoderError += (_, _) => { if (player == next) Stop(); };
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
        if (Id == null) return;
        Id = null;
        Title = "";
        Changed?.Invoke();
    }
}
