using System.Windows.Media;

namespace DailyFinds;

internal interface IPreviewPlayer : IDisposable
{
    bool Playing { get; }
    /// <summary>Raised when a preview ends, is stopped, or cannot play.</summary>
    event Action<bool>? Stopped;
    Task Play(Uri audio, CancellationToken c);
    void Stop();
}

/// <summary>Downloads a preview to a temporary file, plays it, and deletes it.</summary>
internal sealed class PreviewPlayer : IPreviewPlayer
{
    private const int MostBytes = 20 * 1024 * 1024;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MostBytes };
    private MediaPlayer? player;
    private string? file;

    public bool Playing => player != null;
    public event Action<bool>? Stopped;

    public async Task Play(Uri audio, CancellationToken c)
    {
        Stop();
        byte[] sound = await Client.GetByteArrayAsync(audio, c);
        string type = Path.GetExtension(audio.AbsolutePath).ToLowerInvariant() is ".m4a" or ".aac" ? ".m4a" : ".mp3";
        string path = Path.Combine(Path.GetTempPath(), "DailyFinds-" + Guid.NewGuid().ToString("N") + type);
        try { await File.WriteAllBytesAsync(path, sound, c); }
        catch { Delete(path); throw; }
        file = path;
        player = new MediaPlayer();
        player.MediaEnded += (_, _) => End(true);
        player.MediaFailed += (_, _) => End(false);
        player.Open(new Uri(path));
        player.Play();
    }

    public void Stop() => End(true);

    private void End(bool worked)
    {
        if (player == null) return;
        player.Stop();
        player.Close();
        player = null;
        if (file != null) Delete(file);
        file = null;
        Stopped?.Invoke(worked);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Windows clears its temporary folder. */ }
    }

    public void Dispose() => Stop();
}
