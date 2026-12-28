namespace DailyFinds;

public static class Streak
{
    /// <summary>Days in a row with a listen. Today not having one yet does not end it.</summary>
    public static (int Current, int Best) Count(IEnumerable<DateOnly> days, DateOnly today)
    {
        var active = days.ToHashSet();
        int best = 0, run = 0;
        DateOnly? last = null;
        foreach (var day in active.Order())
        {
            run = last?.AddDays(1) == day ? run + 1 : 1;
            best = Math.Max(best, run);
            last = day;
        }
        int current = 0;
        for (var day = active.Contains(today) ? today : today.AddDays(-1); active.Contains(day); day = day.AddDays(-1)) current++;
        return (current, best);
    }
}
