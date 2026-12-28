using System.Runtime.InteropServices;

namespace DailyFinds;

/// <summary>What GTK's own C# layer has no words for.</summary>
internal static partial class Native
{
    [LibraryImport("libgobject-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)] private static partial uint g_signal_lookup(string name, nuint type);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_signal_emitv(nint values, uint signal, uint detail, nint result);
    [LibraryImport("libgobject-2.0.so.0")] private static partial nint g_value_init(nint value, nuint type);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_value_set_object(nint value, nint thing);
    [LibraryImport("libgobject-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)] private static partial void g_value_set_string(nint value, string text);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_value_set_int(nint value, int number);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_value_unset(nint value);
    [LibraryImport("libgobject-2.0.so.0")] private static partial nuint g_type_from_name([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    private const int ValueSize = 24, Assertive = 2;
    private const nuint IntType = 6 << 2, StringType = 16 << 2;

    /// <summary>Has the screen reader say something. The signal is newer than GTK 3 itself: it came with ATK 2.50.</summary>
    /// <returns>False when this system has no way to do it.</returns>
    internal static unsafe bool Announce(GLib.Object from, string text)
    {
        nuint kind = g_type_from_name("AtkObject");
        uint signal = kind == 0 ? 0 : g_signal_lookup("notification", kind);
        bool level = signal != 0;
        if (!level) signal = kind == 0 ? 0 : g_signal_lookup("announcement", kind);
        if (signal == 0) return false;
        // Passed as values and not as loose arguments, which some processors take in another way.
        byte* room = stackalloc byte[ValueSize * 3];
        new Span<byte>(room, ValueSize * 3).Clear();
        nint first = (nint)room, second = first + ValueSize, third = second + ValueSize;
        g_value_init(first, kind);
        g_value_set_object(first, from.Handle);
        g_value_init(second, StringType);
        g_value_set_string(second, text);
        if (level) { g_value_init(third, IntType); g_value_set_int(third, Assertive); }
        g_signal_emitv(first, signal, 0, 0);
        g_value_unset(first);
        g_value_unset(second);
        return true;
    }
}
