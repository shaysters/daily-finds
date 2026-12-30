using BackgroundTasks;
using UserNotifications;

namespace DailyFinds;

/// <summary>Finds each day's music, and hands iOS the notifications about it ahead of time. Used on the main thread.</summary>
internal sealed class Keeper(Services app)
{
    private Task? work;
    private bool again;
    private string? problem;
    private CancellationTokenSource stop = new();
    private nint behind = UIApplication.BackgroundTaskInvalid;

    /// <summary>A problem that is new.</summary>
    internal event Action<string>? Trouble;
    internal event Action? Done;
    /// <summary>What iOS allows became known.</summary>
    internal event Action? Asked;
    internal bool Working => work != null;

    /// <summary>Fills what is missing. While it is busy, it looks once more afterwards.</summary>
    internal Task Work()
    {
        if (!app.Library.HasChoices || app.Connecting) return Task.CompletedTask;
        if (work != null) { again = true; return work; }
        if (stop.IsCancellationRequested) stop = new();
        return work = Run(stop.Token);
    }

    /// <summary>iOS wants the work to end.</summary>
    internal void Pause() { if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active) stop.Cancel(); }

    private async Task Run(CancellationToken c)
    {
        await Task.Yield();
        try
        {
            do
            {
                again = false;
                await app.Syncing.Before(missing: app.Library.Day(app.Days.Today) == null);
                Report(await Task.Run(async () =>
                {
                    var today = await app.Days.GetToday(c);
                    string? missing = today.Day == null ? today.Problem : await app.Days.FillMissing(c);
                    if (today.Day == null) return missing;
                    // The next day comes before older ones here, because its notification needs it. What it takes, they leave alone.
                    await app.Days.PrepareTomorrow(c);
                    await app.Days.FillMissedDays(c);
                    return missing;
                }));
            } while (again && !c.IsCancellationRequested);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is SourceException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Report(error is SourceException ? Picker.CannotReach : "Something could not be saved. " + error.Message);
        }
        catch (Exception) { Report($"Something went wrong while finding music. {AppInfo.Name} will try again."); }
        finally { work = null; }
        // Someone came back while iOS was still ending this.
        if (again && c.IsCancellationRequested) { _ = Work(); return; }
        Plan();
        Done?.Invoke();
    }

    private void Report(string? text)
    {
        if (text == problem) return;
        problem = text;
        if (text != null) Trouble?.Invoke(text);
    }

    /// <summary>The next choices or blocks can meet the same problem, and then it is worth hearing again.</summary>
    internal void Forget() => problem = null;

    /// <summary>The app was just left. iOS gives a little time to finish.</summary>
    /// <param name="sending">What still goes to other devices.</param>
    internal void FinishBehind(Task? sending = null)
    {
        if (work == null && sending == null || behind != UIApplication.BackgroundTaskInvalid) return;
        behind = UIApplication.SharedApplication.BeginBackgroundTask(() => { Pause(); Ended(); });
        _ = Task.WhenAll(work ?? Task.CompletedTask, sending ?? Task.CompletedTask).ContinueWith(_ => UIApplication.SharedApplication.InvokeOnMainThread(Ended));
    }

    private void Ended()
    {
        if (behind == UIApplication.BackgroundTaskInvalid) return;
        nint ending = behind;
        behind = UIApplication.BackgroundTaskInvalid;
        UIApplication.SharedApplication.EndBackgroundTask(ending);
    }

    // ---- Notifications ----

    /// <summary>False when iOS holds the app's notifications back.</summary>
    internal bool Allowed { get; private set; } = true;

    internal void Ask() => UNUserNotificationCenter.Current.GetNotificationSettings(now => UIApplication.SharedApplication.InvokeOnMainThread(() =>
    {
        // After moving to a new phone the choice is there, but the phone never asked.
        if (now.AuthorizationStatus == UNAuthorizationStatus.NotDetermined && app.Library.HasChoices && app.Library.Choices.Notify)
        {
            UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound, (_, _) => UIApplication.SharedApplication.InvokeOnMainThread(Ask));
            return;
        }
        Allowed = now.AuthorizationStatus != UNAuthorizationStatus.Denied;
        Asked?.Invoke();
    }));

    internal void Clear() => UNUserNotificationCenter.Current.RemoveAllDeliveredNotifications();

    /// <summary>The notifications of the coming days, in place of the ones handed over before.</summary>
    internal void Plan()
    {
        TimeZoneInfo.ClearCachedData();
        var center = UNUserNotificationCenter.Current;
        center.RemoveAllPendingNotificationRequests();
        foreach (var (when, text, quiet) in DayNotice.Coming(app.Library, DateTime.Now, app.Days.Fingerprint()))
        {
            var content = new UNMutableNotificationContent { Title = "Today's picks", Body = text };
            if (!quiet) content.Sound = UNNotificationSound.Default;
            // By the clock on the wall, so it also comes at the right time after travelling.
            var at = new NSDateComponents { Calendar = new NSCalendar(NSCalendarType.Gregorian), Year = when.Year, Month = when.Month, Day = when.Day, Hour = when.Hour, Minute = when.Minute };
            center.AddNotificationRequest(UNNotificationRequest.FromIdentifier($"day-{when:yyyyMMdd}", content, UNCalendarNotificationTrigger.CreateTrigger(at, false)), null);
        }
        if (!app.Library.HasChoices) return;
        var next = new BGAppRefreshTaskRequest(AppDelegate.NextTask) { EarliestBeginDate = NSDate.FromTimeIntervalSinceNow(4 * 60 * 60) };
        // It can be turned off on the phone, and then the picks come when the app is opened.
        BGTaskScheduler.Shared.Submit(next, out _);
    }
}
