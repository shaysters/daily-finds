using System.Globalization;
using DailyFinds;

if (args is ["--version"]) { Console.WriteLine($"{AppInfo.Name} {Services.Version}"); return 0; }
GLib.Global.ProgramName = Desktop.Id;
GLib.Global.ApplicationName = AppInfo.Name;
Application.Init();
SynchronizationContext.SetSynchronizationContext(new GLib.GLibSynchronizationContext());

// Only one copy runs. Opening it again brings the window of the first one back.
bool background = args.Contains("--background");
MainWindow? main = null;
var single = new Application(Desktop.Id, GLib.ApplicationFlags.None);
single.Activated += (_, _) => main?.Open();
if (single.Register(GLib.Cancellable.Current) && single.IsRemote)
{
    if (!background) single.Activate();
    Gdk.Display.Default.Flush();
    return 0;
}
return new Start(background).Run(window => main = window);

namespace DailyFinds
{
    /// <summary>Opens the app, and keeps it going until someone quits.</summary>
    internal sealed class Start(bool background)
    {
        private Services app = null!;
        private MainWindow main = null!;

        internal static string Folder => System.Environment.GetEnvironmentVariable("DAILYFINDS_FOLDER") ??
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData, System.Environment.SpecialFolderOption.DoNotVerify), "daily-finds");

        internal int Run(Action<MainWindow> ready)
        {
            app = new(Folder);
            Desktop.Use(app.Library.Choices.Appearance);
            if (!app.Library.HasChoices && !Setup()) return 0;
            main = new(app, Applied);
            ready(main);
            app.Done += Notice;
            // Opened by itself at login, it waits in the background.
            if (!background || !app.Library.Choices.Notify) main.Open();
            main.Start();
            GLib.Timeout.AddSeconds(30, () => { main.Tick(); Notice(); return true; });
            Application.Run();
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
                bool night = library.Choices.NewDayAt < new TimeOnly(6, 0) && DateTime.Now.Hour < 6;
                Desktop.Notify("Today's picks", DayNotice.Text(day).ReplaceLineEndings("\n"), !night, () => Application.Invoke((_, _) => { main.Open(); main.GoToday(); }));
            }
            Services.Try(() => library.SaveNotice(day.Date));
        }
    }
}
