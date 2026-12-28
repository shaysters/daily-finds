using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DailyFinds;

/// <summary>What the app does outside its own windows: the notification, opening at login, light and dark.</summary>
internal static partial class Desktop
{
    internal const string Id = "io.github.shaysters.dailyfinds";

    // ---- Links ----

    internal static bool OpenAddress(Uri address)
    {
        try
        {
            var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            start.ArgumentList.Add(address.AbsoluteUri);
            return Process.Start(start) != null;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    // ---- Opening at login ----

    /// <summary>Every desktop reads this folder when someone logs in.</summary>
    internal static string LoginFile => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "autostart", Id + ".desktop");

    internal static string LoginText(string program) => $"""
        [Desktop Entry]
        Type=Application
        Name={AppInfo.Name}
        Comment=Shows a notification when the day's new picks come
        Exec="{program.Replace("\\", "\\\\\\\\").Replace("\"", "\\\\\"").Replace("$", "\\\\$").Replace("`", "\\\\`").Replace("%", "%%")}" --background
        Icon={Id}
        Terminal=false

        """;

    internal static void OpenAtLogin(bool on)
    {
        if (!on) { File.Delete(LoginFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(LoginFile)!);
        File.WriteAllText(LoginFile, LoginText(Program));
    }

    /// <summary>The small script that starts the app says where it is.</summary>
    private static string Program => System.Environment.GetEnvironmentVariable("DAILYFINDS_LAUNCHER") is { Length: > 0 } script && File.Exists(script) ? script : System.Environment.ProcessPath!;

    // ---- Light and dark ----

    private static (string Theme, bool Dark)? own;

    internal static void Use(AppearanceMode mode)
    {
        if (Settings.Default is not { } look) return;
        own ??= (look.ThemeName, look.ApplicationPreferDarkTheme);
        var (theme, dark) = own.Value;
        // Many themes have a dark twin with this ending.
        look.ThemeName = mode == AppearanceMode.Light && theme.EndsWith("-dark", StringComparison.OrdinalIgnoreCase) ? theme[..^5] : theme;
        look.ApplicationPreferDarkTheme = mode switch { AppearanceMode.Light => false, AppearanceMode.Dark => true, _ => dark };
    }

    // ---- The notification ----

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Chosen(nint notice, nint action, nint data);
    // Kept, because the notification service calls it later.
    private static Chosen? chosen;
    private static nint notice;

    /// <returns>False when this computer cannot show it.</returns>
    internal static bool Notify(string title, string text, bool sound, Action open)
    {
        try
        {
            if (!notify_is_initted() && !notify_init(AppInfo.Name)) return false;
            ClearNotice();
            notice = notify_notification_new(title, GLib.Markup.EscapeText(text), Id);
            notify_notification_set_hint_string(notice, "desktop-entry", Id);
            if (sound) notify_notification_set_hint_string(notice, "sound-name", "message-new-instant");
            chosen = (_, _, _) => open();
            notify_notification_add_action(notice, "default", "Open", Marshal.GetFunctionPointerForDelegate(chosen), 0, 0);
            return notify_notification_show(notice, 0);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    internal static void ClearNotice()
    {
        if (notice == 0) return;
        notify_notification_close(notice, 0);
        g_object_unref(notice);
        notice = 0;
    }

    [LibraryImport("libnotify.so.4", StringMarshalling = StringMarshalling.Utf8)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool notify_init(string name);
    [LibraryImport("libnotify.so.4")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool notify_is_initted();
    [LibraryImport("libnotify.so.4", StringMarshalling = StringMarshalling.Utf8)] private static partial nint notify_notification_new(string title, string text, string icon);
    [LibraryImport("libnotify.so.4", StringMarshalling = StringMarshalling.Utf8)] private static partial void notify_notification_set_hint_string(nint notice, string key, string value);
    [LibraryImport("libnotify.so.4", StringMarshalling = StringMarshalling.Utf8)] private static partial void notify_notification_add_action(nint notice, string action, string label, nint chosen, nint data, nint free);
    [LibraryImport("libnotify.so.4")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool notify_notification_show(nint notice, nint error);
    [LibraryImport("libnotify.so.4")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool notify_notification_close(nint notice, nint error);
    [LibraryImport("libgobject-2.0.so.0")] private static partial void g_object_unref(nint thing);
}
