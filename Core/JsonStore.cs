using System.Text.Json;
using System.Text.Json.Serialization;

namespace DailyFinds;

/// <summary>One saved file. A file that cannot be read is left alone and never written over.</summary>
internal sealed class JsonStore<T> where T : class
{
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string path;
    internal string Name => Path.GetFileName(path);
    internal bool Existed { get; }
    internal bool Damaged { get; }
    internal T Value { get; private set; }
    private bool held;

    /// <param name="disposable">True for data that can be made again, so a damaged copy may be replaced.</param>
    internal JsonStore(string folder, string name, T empty, Func<T, bool>? valid = null, bool disposable = false)
    {
        path = Path.Combine(folder, name);
        Value = empty;
        Existed = File.Exists(path);
        if (!Existed) return;
        try
        {
            using var file = Open(path);
            if (JsonSerializer.Deserialize<T>(file, Options) is { } saved && valid?.Invoke(saved) != false) Value = saved;
            else Damaged = !disposable;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            Damaged = !disposable;
        }
    }

    // A backup or virus scanner can hold a file for a moment.
    private static FileStream Open(string path)
    {
        for (int turn = 0; ; turn++)
        {
            try { return File.OpenRead(path); }
            catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33 && turn < 30) { Thread.Sleep(100); }
        }
    }

    private static void Replace(string stage, string path)
    {
        for (int turn = 0; ; turn++)
        {
            try { File.Move(stage, path, overwrite: true); return; }
            // Windows also calls it access denied. This can run on the window's own thread, so it is not for long.
            catch (Exception error) when (OperatingSystem.IsWindows() && turn < 10 && (error is UnauthorizedAccessException || (error.HResult & 0xFFFF) is 32 or 33)) { Thread.Sleep(100); }
        }
    }

    /// <summary>Writes the file once after many changes. When that fails, none of them count.</summary>
    internal void Once(Action work)
    {
        var before = Value;
        held = true;
        try { work(); }
        finally
        {
            held = false;
            var next = Value;
            Value = before;
            if (!ReferenceEquals(next, before)) Save(next);
        }
    }

    internal void Save(T next)
    {
        if (Damaged) throw new InvalidDataException(Words.Of("{file} could not be read, so it was left as it is and nothing new was saved to it.", Name));
        if (held) { Value = next; return; }
        string folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        string stage = Path.Combine(folder, ".saving-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, next, Options);
                output.Flush(flushToDisk: true);
            }
            Replace(stage, path);
            Value = next;
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }
}
