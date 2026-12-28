namespace DailyFinds;

internal static class DailyNotice
{
    /// <summary>True once for each day's picks.</summary>
    internal static bool Due(DateOnly today, DateOnly? lastShown) =>
        // A date more than a time zone ahead was kept while the clock was wrong.
        lastShown is not { } last || last.DayNumber - today.DayNumber is < 0 or > 1;

    /// <summary>Saves the choices. Turning the notice on should not set it off straight away, for picks already there.</summary>
    internal static void Save(Library library, Choices next, DateTimeOffset localNow)
    {
        bool turnedOn = next.Notify && !library.Choices.Notify;
        library.SaveChoices(next);
        var today = DayService.DayAt(localNow, library);
        if (turnedOn && Due(today, library.LastNotice)) library.SaveNotice(today);
    }

    internal static string Text(DayPicks day) =>
        Fit(string.Join("\r\n", day.Picks.Select(pick => $"{pick.Kind}: {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}")), 255);

    internal static string Fit(string text, int most) => text.Length <= most ? text : text[..(most - 3)] + "...";
}
