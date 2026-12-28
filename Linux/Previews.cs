using System.Runtime.InteropServices;

namespace DailyFinds;

/// <summary>Plays one short preview at a time, with GStreamer, which comes with nearly every Linux desktop.</summary>
internal sealed partial class Previews(PreviewFinder finder)
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 20 * 1024 * 1024 };
    private nint player;
    private string? file;
    private CancellationTokenSource? finding;

    /// <summary>The pick that is playing or being looked for.</summary>
    internal string? Id { get; private set; }
    internal string Title { get; private set; } = "";
    /// <summary>True while a sound is open.</summary>
    internal bool Sounding => player != 0;
    /// <summary>For tests, which must be silent.</summary>
    internal bool Silent { get; set; }
    internal event Action? Changed;
    /// <summary>Something this computer needs before it can play sound.</summary>
    internal event Action<string>? Needs;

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
            string? trouble = await Start(sound, search.Token);
            if (search.IsCancellationRequested) return PreviewEnd.Stopped;
            if (trouble != null) { Stop(); Needs?.Invoke(trouble); return PreviewEnd.Stopped; }
            Title = hit.Title;
            Changed?.Invoke();
            return PreviewEnd.Playing;
        }
        catch (Exception) when (search.IsCancellationRequested) { return PreviewEnd.Stopped; }
        catch (Exception) { Stop(); return PreviewEnd.Unreachable; }
    }

    internal const string NoPlayer = "This computer cannot play the preview. Install the GStreamer packages named in the guide, and open the app again.";

    /// <returns>Null when it plays, or what is missing.</returns>
    internal async Task<string?> Start(byte[] sound, CancellationToken stop)
    {
        string path = file = Path.Combine(Path.GetTempPath(), $"daily-finds-{Guid.NewGuid():N}");
        await File.WriteAllBytesAsync(path, sound, stop);
        if (stop.IsCancellationRequested) { File.Delete(path); return null; }
        try
        {
            if (!gst_is_initialized() && !gst_init_check(0, 0, 0)) return NoPlayer;
            player = gst_element_factory_make("playbin", 0);
            if (player == 0) return NoPlayer;
            nint address = g_filename_to_uri(path, 0, 0);
            g_object_set_property(player, "uri", address);
            g_free(address);
            if (Silent && gst_element_factory_make("fakesink", 0) is var quiet && quiet != 0) Sink(quiet);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return NoPlayer; }
        nint mine = player;
        gst_element_set_state(mine, Playing);
        // A missing decoder only shows once it has started.
        for (int wait = 0; wait < 40; wait++)
        {
            switch (Heard(mine))
            {
                case Failed: return NoPlayer;
                case Ended: case Started: Watch(mine); return null;
            }
            await Task.Delay(50, stop);
            if (player != mine) return null;
        }
        Watch(mine);
        return null;
    }

    private void Watch(nint mine) => GLib.Timeout.Add(200, () =>
    {
        if (player != mine) return false;
        if (Heard(mine) is Ended or Failed) { Stop(); return false; }
        return true;
    });

    internal void Stop()
    {
        finding?.Cancel();
        finding = null;
        if (player != 0)
        {
            nint old = player;
            player = 0;
            gst_element_set_state(old, Nothing);
            gst_object_unref(old);
        }
        if (file != null) { try { File.Delete(file); } catch (IOException) { } file = null; }
        if (Id == null) return;
        Id = null;
        Title = "";
        Changed?.Invoke();
    }

    // ---- GStreamer ----

    private const int Nothing = 1, Playing = 4;
    private const int Ended = 1 << 0, Failed = 1 << 1, Started = 1 << 28;

    /// <summary>The next thing GStreamer has to say, or 0.</summary>
    private static int Heard(nint player)
    {
        nint bus = gst_element_get_bus(player);
        try
        {
            // All at once, because everything that is not asked for is thrown away.
            nint message = gst_bus_timed_pop_filtered(bus, 0, Failed | Ended | Started);
            if (message == 0) return 0;
            // The kind comes right after the 64 bytes that every GstMiniObject starts with.
            int kind = Marshal.ReadInt32(message, 64);
            gst_mini_object_unref(message);
            return kind;
        }
        finally { gst_object_unref(bus); }
    }

    private static unsafe void Set(nint thing, string name, nuint type, Action<nint> fill)
    {
        byte* room = stackalloc byte[24];
        new Span<byte>(room, 24).Clear();
        g_value_init((nint)room, type);
        fill((nint)room);
        g_object_set_property_value(thing, name, (nint)room);
        g_value_unset((nint)room);
    }

    private static void g_object_set_property(nint thing, string name, nint text) => Set(thing, name, 16 << 2, value => g_value_set_string(value, text));
    private void Sink(nint quiet) => Set(player, "audio-sink", 20 << 2, value => g_value_set_object(value, quiet));

    [LibraryImport("libgstreamer-1.0.so.0")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool gst_is_initialized();
    [LibraryImport("libgstreamer-1.0.so.0")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool gst_init_check(nint count, nint words, nint error);
    [LibraryImport("libgstreamer-1.0.so.0", StringMarshalling = StringMarshalling.Utf8)] private static partial nint gst_element_factory_make(string kind, nint name);
    [LibraryImport("libgstreamer-1.0.so.0")] private static partial int gst_element_set_state(nint player, int state);
    [LibraryImport("libgstreamer-1.0.so.0")] private static partial nint gst_element_get_bus(nint player);
    [LibraryImport("libgstreamer-1.0.so.0")] private static partial nint gst_bus_timed_pop_filtered(nint bus, ulong wait, int kinds);
    [LibraryImport("libgstreamer-1.0.so.0")] private static partial void gst_mini_object_unref(nint thing);
    [LibraryImport("libgstreamer-1.0.so.0")] private static partial void gst_object_unref(nint thing);
    [LibraryImport("libglib-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)] private static partial nint g_filename_to_uri(string file, nint host, nint error);
    [LibraryImport("libglib-2.0.so.0")] private static partial void g_free(nint memory);
    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_set_property", StringMarshalling = StringMarshalling.Utf8)] private static partial void g_object_set_property_value(nint thing, string name, nint value);
    [LibraryImport("libgobject-2.0.so.0")] private static partial nint g_value_init(nint value, nuint type);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_value_set_string(nint value, nint text);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_value_set_object(nint value, nint thing);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_value_unset(nint value);
}
