using System.Globalization;
using DailyFinds;

if (args is ["--version"]) { Console.WriteLine($"{AppInfo.Name} {Services.Version}"); return 0; }
GLib.Global.ApplicationName = AppInfo.Name;
Application.Init();
SynchronizationContext.SetSynchronizationContext(new GLib.GLibSynchronizationContext());

// Only one copy runs. Opening it again brings the window of the first one back.
bool background = args.Contains("--background");
MainWindow? main = null;
var single = new Application(Desktop.Id, GLib.ApplicationFlags.None);
single.Activated += (_, _) => { if (main != null) main.Open(); else Ui.Front?.Present(); };
bool registered = false;
for (int attempt = 0; attempt < 2 && !registered; attempt++)
{
    // It fails when the first copy ends at this very moment, or when the desktop has no message bus.
    try { registered = single.Register(GLib.Cancellable.Current); }
    catch (GLib.GException) { Thread.Sleep(500); }
}
if (registered && single.IsRemote)
{
    // This tells the first copy, and waits until that has been sent.
    return background ? 0 : single.Run(AppInfo.Name, []);
}

// Without a message bus, the check above cannot tell. Two copies would save over each other's finds.
using var alone = Desktop.Alone(Start.Folder);
if (alone == null)
{
    if (!background) Ui.Show("Already running", $"{AppInfo.Name} is already running. To close it, press Control Q in its window, or log out and in again.");
    return 0;
}

// Without this, GTK would close the app without a word.
bool showing = false;
GLib.ExceptionManager.UnhandledException += failed =>
{
    failed.ExitApplication = false;
    Console.Error.WriteLine(failed.ExceptionObject);
    if (showing) return;
    showing = true;
    var error = failed.ExceptionObject as Exception;
    try { Ui.Show("Something went wrong", $"{AppInfo.Name} is still running, but the last thing may not have worked. Your finds are saved.\n\nWhat happened, if you want to report it:\n{(error?.InnerException ?? error)?.Message}"); }
    finally { showing = false; }
};
int ended = new Start(background).Run(window => main = window);
GC.KeepAlive(single);
return ended;

namespace DailyFinds
{
    /// <summary>Opens the app, and keeps it going until someone quits.</summary>
    internal sealed class Start(bool background)
    {
        private Services app = null!;
        private MainWindow main = null!;
        private IReadOnlyList<SyncWay> sync = [];

        internal static string Folder => System.Environment.GetEnvironmentVariable("DAILYFINDS_FOLDER") ??
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData, System.Environment.SpecialFolderOption.DoNotVerify), "daily-finds");

        internal int Run(Action<MainWindow> ready)
        {
            app = new(Folder);
            Desktop.Use(app.Library.Choices.Appearance);
            string? news = null;
            Services.Try(() => news = WhatsNew.Take(app.Library, "Linux", Services.Version));
            if (!app.Library.HasChoices && !Setup()) return 0;
            main = new(app, Applied) { Changes = news, FirstSync = sync };
            ready(main);
            app.Done += Notice;
            // Opened by itself at login, it waits in the background.
            if (!background || !app.Library.Choices.Notify) main.Open();
            // First, because Start can show a box that waits for an answer.
            GLib.Timeout.AddSeconds(30, () => { main.Tick(); Notice(); return true; });
            main.Start();
            do Application.Run(); while (!main.SendLast());
            main.Previews.Stop();
            app.Close();
            return 0;
        }

        private bool Setup()
        {
            using var window = new SettingsWindow(app, Choices.Default, true);
            if (window.Run() is not { } chosen) return false;
            while (Services.Try(() => DayNotice.Save(app.Library, chosen, DateTimeOffset.Now)) is { } trouble)
                if (!Ui.Ask("Not saved", trouble, "&Try Again", "&Quit")) return false;
            Applied(chosen, Choices.Default);
            sync = window.SyncResult;
            return true;
        }

        /// <summary>What a change in the settings means outside the app's own files.</summary>
        private void Applied(Choices now, Choices before)
        {
            Desktop.Use(now.Appearance);
            if (now.StartWithWindows == before.StartWithWindows && now.StartWithWindows == File.Exists(Desktop.LoginFile)) return;
            if (Services.Try(() => Desktop.OpenAtLogin(now.StartWithWindows)) is { } trouble) Ui.Show("Opening at login could not be changed", trouble);
        }

        /// <summary>Shows the day's picks once, if they are there. Someone who has the app in front is told there.</summary>
        private void Notice()
        {
            var library = app.Library;
            if (!library.HasChoices || !library.Choices.Notify || !DayNotice.Due(app.Days.Today, library.LastNotice)) return;
            DayPicks? day = null;
            if (Services.Try(() => day = app.Days.Ready()) != null || day?.Date != app.Days.Today || day.Missing().Any() && app.Working) return;
            if (!main.InFront)
            {
                // Tried again a little later when it cannot be shown yet, as just after logging in.
                bool night = library.Choices.NewDayAt < new TimeOnly(6, 0) && DateTime.Now.Hour < 6;
                if (!Desktop.Notify("Today's picks", DayNotice.Text(day).ReplaceLineEndings("\n"), !night, () => Application.Invoke((_, _) => { main.Open(); main.GoToday(); }))) return;
            }
            Services.Try(() => library.SaveNotice(day.Date));
        }
    }
}
