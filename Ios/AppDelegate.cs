using BackgroundTasks;
using UserNotifications;

namespace DailyFinds;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate, IUNUserNotificationCenterDelegate
{
    internal const string NextTask = "io.github.shaysters.dailyfinds.next";
    /// <summary>Everything the screens work with, once the saved files and lists have been read.</summary>
    internal static Task<Services> Ready { get; private set; } = null!;

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "User");
        // Tests bring their own files.
        folder = Environment.GetEnvironmentVariable("DAILYFINDS_FOLDER") ?? folder;
        Ready = Task.Run(() => new Services(folder));
        UNUserNotificationCenter.Current.Delegate = this;
        // This has to be told before the start is over.
        BGTaskScheduler.Shared.Register(NextTask, null, task => InvokeOnMainThread(() => _ = Background(task)));
        return true;
    }

    /// <summary>iOS lets the app work for a moment while it is closed.</summary>
    private static async Task Background(BGTask task)
    {
        Services? app = null;
        task.ExpirationHandler = () => UIApplication.SharedApplication.InvokeOnMainThread(() => app?.Keeper.Pause());
        try
        {
            app = await Ready;
            await app.Keeper.Work();
            app.Keeper.Plan();
            task.SetTaskCompleted(true);
        }
        catch (Exception) { task.SetTaskCompleted(false); }
    }

    /// <summary>With the app open, it tells about new picks itself.</summary>
    [Export("userNotificationCenter:willPresentNotification:withCompletionHandler:")]
    public void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> done) => done(UNNotificationPresentationOptions.None);

    [Export("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:")]
    public void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action done)
    {
        SceneDelegate.ShowToday();
        done();
    }
}

[Register("SceneDelegate")]
public sealed class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    private static SceneDelegate? current;
    private static bool wantsToday;
    private Services? app;

    [Export("window")]
    public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions options)
    {
        if (scene is not UIWindowScene place) return;
        current = this;
        Window = new MagicWindow(place) { RootViewController = new Opening() };
        Window.MakeKeyAndVisible();
        _ = Open();
    }

    private async Task Open()
    {
        app = await AppDelegate.Ready;
        ((MagicWindow)Window!).App = app;
        Look(app.Choices.Appearance);
        app.Lookout = Look;
        app.Begun = connect => Window!.RootViewController = new Tabs(app) { Connect = connect };
        string? news = null;
        Services.Try(() => news = WhatsNew.Take(app.Library, Services.System, app.Version));
        Window!.RootViewController = app.Library.HasChoices ? new Tabs(app) { News = news, Connect = app.Syncing.Planned } : new UINavigationController(new SetupScreen(app));
        if (wantsToday) ShowToday();
        // iOS can also start the app without anyone there.
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Background) _ = app.Syncing.Wake();
    }

    private void Look(AppearanceMode mode)
    {
        if (Window != null) Window.OverrideUserInterfaceStyle = mode switch { AppearanceMode.Light => UIUserInterfaceStyle.Light, AppearanceMode.Dark => UIUserInterfaceStyle.Dark, _ => UIUserInterfaceStyle.Unspecified };
    }

    /// <summary>After a tap on the notification. The app can still be opening then.</summary>
    internal static void ShowToday()
    {
        wantsToday = current?.Window?.RootViewController is not Tabs;
        if (current?.Window?.RootViewController is Tabs tabs) tabs.GoToday();
    }

    [Export("sceneDidBecomeActive:")]
    public void DidBecomeActive(UIScene scene)
    {
        if (app != null) { app.Behind = false; _ = app.Syncing.Wake(); }
        (Window?.RootViewController as Tabs)?.Came();
    }

    [Export("sceneWillResignActive:")]
    public void WillResignActive(UIScene scene) => (Window?.RootViewController as Tabs)?.Went();

    [Export("sceneDidEnterBackground:")]
    public void DidEnterBackground(UIScene scene)
    {
        if (app == null) return;
        app.Previews.Stop();
        app.Leaving();
        app.Behind = true;
        app.Keeper.Plan();
        // After a change to the settings, the next day has to be made again for its notification.
        _ = app.Keeper.Work();
        app.Syncing.Sleep();
        // What was changed last still goes out, in the time that iOS gives.
        app.Keeper.FinishBehind(app.Syncing.Any && app.Syncing.Waiting ? Last(app) : null);

        static async Task Last(Services app)
        {
            await app.Syncing.Now(false);
            // Other picks can have come in for tomorrow, and the notification names them.
            app.Keeper.Plan();
        }
    }
}

/// <summary>Two fingers, twice, stops the preview wherever VoiceOver is: also on the tabs, a title or a box.</summary>
[Register("MagicWindow")]
internal sealed class MagicWindow(UIWindowScene place) : UIWindow(place)
{
    internal Services? App { get; set; }

    public override bool AccessibilityPerformMagicTap()
    {
        if (App?.Previews.Id == null) return false;
        App.Previews.Stop();
        return true;
    }
}

/// <summary>Shown while the saved files are read, which is quick.</summary>
internal sealed class Opening : UIViewController
{
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.SystemBackground;
        var text = new UILabel { Text = "Opening...", Font = UIFont.PreferredBody!, TranslatesAutoresizingMaskIntoConstraints = false };
        View.AddSubview(text);
        text.CenterXAnchor.ConstraintEqualTo(View.CenterXAnchor).Active = true;
        text.CenterYAnchor.ConstraintEqualTo(View.CenterYAnchor).Active = true;
    }
}
