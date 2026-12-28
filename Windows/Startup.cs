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

    /// <returns>False when Windows would not allow the change.</returns>
    internal bool Set(bool on)
    {
        try
        {
            if (on != IsOn) write(on ? Command : null);
            return true;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }
}
