using System.Security;
using Microsoft.Win32;

namespace DailyFinds;

/// <summary>Starting with Windows, for this user only.</summary>
internal sealed class Startup(Func<string?> read, Action<string?> write)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Entry = "DailyFinds";
    internal static string Command => $"\"{Environment.ProcessPath}\" --tray";

    internal static Startup ForThisUser() => new(
        () => { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue(Entry) as string; },
        value =>
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value == null) key.DeleteValue(Entry, throwOnMissingValue: false);
            else key.SetValue(Entry, value);
        });

    internal bool IsOn => read() == Command;

    /// <summary>After the app moved to another folder, Windows would still start it from the old one. An entry that is gone stays gone, because the user may have removed it.</summary>
    internal void Repair(bool on)
    {
        try { if (on && read() != null && !IsOn) write(Command); }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException) { }
    }

    /// <param name="was">Whether it was on in this copy's own settings. Only then can an entry for another folder be this copy's from before it moved.</param>
    /// <returns>False when Windows would not allow the change.</returns>
    internal bool Set(bool on, bool was = false)
    {
        try
        {
            if (on ? !IsOn : IsOn || was && read() != null) write(on ? Command : null);
            return true;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }
}
