using Android.Runtime;

namespace DailyFinds;

[Application]
public sealed class MainApp(nint handle, JniHandleOwnership transfer) : Application(handle, transfer), Application.IActivityLifecycleCallbacks
{
    private int started;

    /// <summary>Everything the screens work with, once the saved files and lists have been read.</summary>
    internal static Task<Services> Ready { get; private set; } = null!;
    internal static bool OnScreen { get; private set; }

    public override void OnCreate()
    {
        base.OnCreate();
        RegisterActivityLifecycleCallbacks(this);
        string folder = Path.Combine(FilesDir!.AbsolutePath, "User");
        Ready = Task.Run(() => new Services(this, folder));
    }

    public void OnActivityStarted(Activity activity) { started++; OnScreen = true; }

    public void OnActivityStopped(Activity activity)
    {
        if (--started > 0) return;
        OnScreen = false;
        if (Ready.IsCompletedSuccessfully) Ready.Result.Previews.Stop();
    }

    public void OnActivityCreated(Activity activity, Bundle? saved) { }
    public void OnActivityDestroyed(Activity activity) { }
    public void OnActivityPaused(Activity activity) { }
    public void OnActivityResumed(Activity activity) { }
    public void OnActivitySaveInstanceState(Activity activity, Bundle saved) { }
}
