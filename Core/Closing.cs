namespace DailyFinds;

/// <summary>What closing the window does while the daily notification is on, which only comes while the app runs.</summary>
public enum OnClose { Ask, Quit, KeepRunning }

public static class Closing
{
    public static string Question => Words.Of("Close Daily Finds fully?");
    public static string About => Words.Of("Your daily notification only comes while the app is running. If you close it fully, there is none until you open the app again.");
    /// <summary>Only Windows holds on to the files of a running app.</summary>
    public static string Files => Words.Of("While it keeps running, its files stay in use, so close it fully before you move, replace or delete its folder.");
    public static string Quit => Words.Of("Close &Fully");
    public static string Keep => Words.Of("&Keep Running");
    public static string Remember => Words.Of("&Remember my answer. You can change it in Settings, on the App page");

    /// <summary>Asks only when there is something to choose: without the notification, nothing keeps the app running.</summary>
    /// <param name="ask">The answer and whether to remember it, or null to leave the window open.</param>
    /// <param name="save">Saves the changed choices.</param>
    /// <returns>Quit or KeepRunning, or null to leave the window open.</returns>
    public static OnClose? Decide(Choices choices, Func<(OnClose Answer, bool Remember)?> ask, Action<Choices> save)
    {
        if (!choices.Notify) return OnClose.Quit;
        if (choices.Closing != OnClose.Ask) return choices.Closing;
        if (ask() is not { } chosen) return null;
        if (chosen.Remember) save(choices with { Closing = chosen.Answer });
        return chosen.Answer;
    }
}
