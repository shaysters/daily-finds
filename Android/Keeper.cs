using Android.App.Job;

namespace DailyFinds;

/// <summary>Finds each day's music and tells about it, also while the app is closed. Used on the main thread.</summary>
internal sealed class Keeper(Context context, Services app)
{
    private const int JobId = 1, NoticeId = 1;
    private const string Loud = "picks", Quiet = "picks-quiet";
    private Task? work;
    private bool again;
    private string? problem;
    private CancellationTokenSource stop = new();

    /// <summary>A problem that is new.</summary>
    internal event Action<string>? Trouble;
    internal event Action? Done;
    internal bool Working => work != null;

    /// <summary>Fills what is missing. While it is busy, it looks once more afterwards.</summary>
    internal Task Work()
    {
        if (!app.Library.HasChoices || app.Connecting) return Task.CompletedTask;
        if (work != null) { again = true; return work; }
        if (stop.IsCancellationRequested) stop = new();
        return work = Run(stop.Token);
    }

    /// <summary>Android wants the background work to end.</summary>
    internal void Pause() { if (!MainApp.OnScreen) stop.Cancel(); }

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
                    await app.Days.FillMissedDays(c);
                    await app.Days.PrepareTomorrow(c);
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
        Notice();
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

    // ---- The notification ----

    /// <summary>Shows the day's picks once, if they are there.</summary>
    internal void Notice()
    {
        TimeZoneInfo.ClearCachedData();
        if (!app.Library.HasChoices || !app.Library.Choices.Notify || !DayNotice.Due(app.Days.Today, app.Library.LastNotice)) return;
        DayPicks? day = null;
        if (Services.Try(() => day = app.Days.Ready()) != null || day?.Date != app.Days.Today || day.Missing().Any() && Working) return;
        // Someone who has the app open is told there.
        if (!MainApp.OnScreen) Show(day);
        Services.Try(() => app.Library.SaveNotice(day.Date));
    }

    private void Show(DayPicks day)
    {
        var manager = (NotificationManager)context.GetSystemService(Context.NotificationService)!;
        manager.CreateNotificationChannel(new(Loud, "New picks", NotificationImportance.Default));
        manager.CreateNotificationChannel(new(Quiet, "New picks at night, without sound", NotificationImportance.Low));
        bool night = app.Library.Choices.NewDayAt < new TimeOnly(6, 0);
        var open = new Intent(context, typeof(MainActivity)).SetAction(MainActivity.ShowToday).AddFlags(MainActivity.Front);
        string text = DayNotice.Text(day).ReplaceLineEndings("\n");
        manager.Notify(NoticeId, new Notification.Builder(context, night ? Quiet : Loud).SetSmallIcon(Resource.Drawable.note)!.SetContentTitle("Today's picks")!
            .SetContentText(text.Replace("\n", ". "))!.SetStyle(new Notification.BigTextStyle().BigText(text))!.SetAutoCancel(true)!
            .SetContentIntent(PendingIntent.GetActivity(context, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent))!.Build());
    }

    /// <summary>False when Android's own settings hold the app's notifications back.</summary>
    internal bool Allowed => ((NotificationManager)context.GetSystemService(Context.NotificationService)!).AreNotificationsEnabled();

    /// <summary>The day's picks were seen in the app, so they are not news any more.</summary>
    internal void Seen(DayPicks day)
    {
        if (MainApp.OnScreen && day.Date == app.Days.Today && !day.Missing().Any() && DayNotice.Due(day.Date, app.Library.LastNotice)) Services.Try(() => app.Library.SaveNotice(day.Date));
    }

    internal void ClearNotice() => ((NotificationManager)context.GetSystemService(Context.NotificationService)!).Cancel(NoticeId);

    // ---- While the app is closed ----

    /// <summary>Asks Android to keep the next day ready, and to wake the app when it starts.</summary>
    internal void Plan()
    {
        if (!app.Library.HasChoices) return;
        var jobs = (JobScheduler)context.GetSystemService(Context.JobSchedulerService)!;
        if (jobs.GetPendingJob(JobId) == null)
            jobs.Schedule(new JobInfo.Builder(JobId, new ComponentName(context, Java.Lang.Class.FromType(typeof(FindJob)))).SetPeriodic(4 * 60 * 60 * 1000)!
                .SetRequiredNetworkType(NetworkType.Any)!.SetPersisted(true)!.Build()!);
        var alarms = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        var wake = PendingIntent.GetBroadcast(context, 0, new Intent(context, typeof(DayReceiver)), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        if (!app.Library.Choices.Notify) { alarms.Cancel(wake); return; }
        TimeZoneInfo.ClearCachedData();
        var next = DayNotice.Next(DateTime.Now, app.Library.Choices.NewDayAt);
        alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, new DateTimeOffset(DateTime.SpecifyKind(next, DateTimeKind.Local)).ToUnixTimeMilliseconds(), wake);
    }
}

[Service(Permission = "android.permission.BIND_JOB_SERVICE", Exported = false)]
public sealed class FindJob : JobService
{
    public override bool OnStartJob(JobParameters? job) { _ = Run(job); return true; }

    private async Task Run(JobParameters? job)
    {
        try { await (await MainApp.Ready).Keeper.Work(); }
        catch (Exception) { /* The next turn tries again. */ }
        JobFinished(job, false);
    }

    public override bool OnStopJob(JobParameters? job)
    {
        if (MainApp.Ready.IsCompletedSuccessfully) MainApp.Ready.Result.Keeper.Pause();
        return false;
    }
}

/// <summary>Wakes when a new day starts, and after anything that makes Android forget or move that moment.</summary>
[BroadcastReceiver(Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimezoneChanged, Intent.ActionTimeChanged])]
public sealed class DayReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) => _ = Run(GoAsync());

    private static async Task Run(PendingResult? result)
    {
        try
        {
            var app = await MainApp.Ready;
            app.Keeper.Notice();
            app.Keeper.Plan();
        }
        catch (Exception) { /* The next job tries again. */ }
        finally { result?.Finish(); }
    }
}
