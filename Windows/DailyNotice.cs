namespace DailyFinds;

internal static class DailyNotice
{
    internal static bool Due(DateOnly today, DateOnly? lastShown) => DayNotice.Due(today, lastShown);
    internal static void Save(Library library, Choices next, DateTimeOffset localNow) => DayNotice.Save(library, next, localNow);

    /// <summary>What fits in a notification on Windows.</summary>
    internal static string Text(DayPicks day) => Fit(DayNotice.Text(day), 255);

    internal static string Fit(string text, int most) => text.Length <= most ? text : text[..(most - 3)] + "...";
}
