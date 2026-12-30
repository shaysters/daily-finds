using Android.Runtime;

namespace DailyFinds;

[Application]
public sealed class MainApp(nint handle, JniHandleOwnership transfer) : Application(handle, transfer), Application.IActivityLifecycleCallbacks
{
    private int started;

    /// <summary>Everything the screens work with, once the saved files and lists have been read.</summary>
    internal static Task<Services> Ready { get; private set; } = null!;
    internal static bool OnScreen { get; private set; }
    /// <summary>What was chosen when the app was left.</summary>
    internal static (Choices, IReadOnlyList<Block>)? Left { get; private set; }

    public override void OnCreate()
    {
        base.OnCreate();
        RegisterActivityLifecycleCallbacks(this);
        string folder = Path.Combine(FilesDir!.AbsolutePath, "User");
        Ready = Task.Run(() => new Services(this, folder));
    }

    public void OnActivityStarted(Activity activity) 
    {
        started++;
        if (OnScreen) return;
        OnScreen = true;
        // While the saved files are still being read, the first screen does this.
        if (Ready.IsCompletedSuccessfully) _ = Ready.Result.Syncing.Wake();
    }

    public void OnActivityStopped(Activity activity)
    {
        if (--started > 0) return;
        if (Ready.IsCompletedSuccessfully) Left = (Ready.Result.Choices, Ready.Result.Library.Blocks);
        OnScreen = false;
        if (!Ready.IsCompletedSuccessfully) return;
        var app = Ready.Result;
        app.Previews.Stop();
        app.Syncing.Sleep();
        // What was changed last still goes out, in the moment that Android leaves for it.
        if (app.Syncing.Any && app.Syncing.Waiting) _ = app.Syncing.Now(false);
    }

    public void OnActivityCreated(Activity activity, Bundle? saved) { }
    public void OnActivityDestroyed(Activity activity) { }
    public void OnActivityPaused(Activity activity) { }
    public void OnActivityResumed(Activity activity) { }
    public void OnActivitySaveInstanceState(Activity activity, Bundle saved) { }
}
