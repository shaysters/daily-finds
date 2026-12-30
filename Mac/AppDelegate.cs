using ServiceManagement;
using UserNotifications;

namespace DailyFinds;

[Register("AppDelegate")]
internal sealed class AppDelegate : NSApplicationDelegate, IUNUserNotificationCenterDelegate
{
    private const string NoticeId = "picks";
    internal Services App { get; private set; } = null!;
    internal MainWindow Main { get; private set; } = null!;
    private NSTimer? clock;

    public override void DidFinishLaunching(NSNotification notification)
    {
        string folder = Path.Combine(NSSearchPath.GetDirectories(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User)[0], AppInfo.Name);
        App = new(System.Environment.GetEnvironmentVariable("DAILYFINDS_FOLDER") ?? folder);
        UseAppearance();
        UNUserNotificationCenter.Current.Delegate = this;
        Main = new(App, Applied);
        App.Done += Notice;
        string? news = null;
        Services.Try(() => news = WhatsNew.Take(App.Library, "Mac", Services.Version));
        Main.Changes = news;
        if (!App.Library.HasChoices && !Setup()) { NSApplication.SharedApplication.Terminate(this); return; }
        // Opened by itself at login, it waits in the background.
        if (!AtLogin) Main.Open();
        Main.Start();
        // Asked again each time, because macOS can forget it when the app is a new version.
        if (App.Library.Choices.Notify) UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound, (_, _) => { });
        clock = NSTimer.CreateRepeatingScheduledTimer(30, _ => { Main.Tick(); Notice(); });
        // It also runs while a box is open.
        NSRunLoop.Main.AddTimer(clock, NSRunLoopMode.Common);
        NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DidWakeNotification, woken => { Main.Tick(); Notice(); _ = App.Syncing.Wake(); });
    }

    /// <summary>macOS says so when it opened the app because the user logged in.</summary>
    private static bool AtLogin => NSAppleEventManager.SharedAppleEventManager.CurrentAppleEvent is { } start && start.ParamDescriptorForKeyword(0x70726474 /* prdt */)?.EnumCodeValue() == 0x6C676974 /* lgit */;

    private bool Setup()
    {
        using var window = new SettingsWindow(App, Choices.Default, true);
        if (window.Run() is not { } chosen) return false;
        while (Services.Try(() => DayNotice.Save(App.Library, chosen, DateTimeOffset.Now)) is { } trouble)
            if (!Ui.Ask(Ui.Box("Not saved", trouble, "Try again", "Quit"))) return false;
        Applied(chosen, Choices.Default);
        Main.FirstSync = window.SyncResult;
        return true;
    }

    /// <summary>What a change in the settings means outside the app's own files.</summary>
    internal void Applied(Choices now, Choices before)
    {
        UseAppearance();
        if (now.Notify) UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound, (allowed, _) => InvokeOnMainThread(() =>
        {
            if (!allowed && !before.Notify) Main.Say($"macOS does not let {AppInfo.Name} show notifications. You can allow them in System Settings, under Notifications.");
        }));
        // What macOS says counts, because it can also be changed in System Settings.
        if (now.StartWithWindows == (SMAppService.MainApp.Status == SMAppServiceStatus.Enabled)) return;
        NSError? error = null;
        bool worked = now.StartWithWindows ? SMAppService.MainApp.Register(out error) : !before.StartWithWindows || SMAppService.MainApp.Unregister(out error);
        if (!worked) Main.Say("Opening at login could not be changed. You can also set it in System Settings, under Login Items.");
    }

    private void UseAppearance() => NSApplication.SharedApplication.Appearance = App.Library.Choices.Appearance switch
    {
        AppearanceMode.Light => NSAppearance.GetAppearance(NSAppearance.NameAqua),
        AppearanceMode.Dark => NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
        _ => null
    };

    // ---- The notification ----

    /// <summary>Shows the day's picks once, if they are there. Someone who has the app in front is told there.</summary>
    private void Notice()
    {
        var library = App.Library;
        if (!library.HasChoices || !library.Choices.Notify || !DayNotice.Due(App.Days.Today, library.LastNotice)) return;
        DayPicks? day = null;
        if (Services.Try(() => day = App.Days.Ready()) != null || day?.Date != App.Days.Today || day.Missing().Any() && App.Working) return;
        if (!Main.InFront)
        {
            bool night = library.Choices.NewDayAt < new TimeOnly(6, 0) && DateTime.Now.Hour < 6;
            var content = new UNMutableNotificationContent { Title = "Today's picks", Body = DayNotice.Text(day).ReplaceLineEndings("\n") };
            if (!night) content.Sound = UNNotificationSound.Default;
            UNUserNotificationCenter.Current.AddNotificationRequest(UNNotificationRequest.FromIdentifier(NoticeId, content, null), null);
        }
        Services.Try(() => library.SaveNotice(day.Date));
    }

    internal static void ClearNotice() => UNUserNotificationCenter.Current.RemoveDeliveredNotifications([NoticeId]);

    /// <summary>With its window closed, the app can still be the one in front.</summary>
    [Export("userNotificationCenter:willPresentNotification:withCompletionHandler:")]
    public void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound);

    [Export("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:")]
    public void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completionHandler)
    {
        InvokeOnMainThread(() => { Main.Open(); Main.GoToday(); });
        completionHandler();
    }

    // ---- The window can be closed while the app keeps running, as on every Mac ----

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => false;
    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows) { if (!hasVisibleWindows) Main?.Open(); return true; }
    public override bool SupportsSecureRestorableState(NSApplication application) => true;
    public override void DidBecomeActive(NSNotification notification) { ClearNotice(); Main?.Tick(); Main?.SayMissed(); _ = App?.Syncing.Wake(); }

    /// <summary>Sends the last changes to the other devices before the app closes, for a few seconds at most.</summary>
    public override NSApplicationTerminateReply ApplicationShouldTerminate(NSApplication sender)
    {
        if (App?.Syncing is not { Any: true, Waiting: true } syncing) return NSApplicationTerminateReply.Now;
        Main?.Window.OrderOut(null);
        _ = Send();
        return NSApplicationTerminateReply.Later;

        async Task Send()
        {
            await Task.WhenAny(syncing.Now(false), Task.Delay(6000));
            sender.ReplyToApplicationShouldTerminate(true);
        }
    }

    public override void WillTerminate(NSNotification notification) { clock?.Invalidate(); Main?.Previews.Stop(); App?.Close(); }
}
