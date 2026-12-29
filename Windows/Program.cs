using System.Diagnostics;

namespace DailyFinds;

internal static class Program
{
    /// <summary>Programs opened from here, such as the browser, start in the folder this one is in. They would keep the app's own folder in use after it has closed.</summary>
    internal static void LeaveFolder() => Directory.SetCurrentDirectory(Environment.SystemDirectory);

    [STAThread]
    private static void Main(string[] args)
    {
        LeaveFolder();
        ApplicationConfiguration.Initialize();
        if (UpdateWorker.Run(args)) return;
        using var instance = new SingleInstance();
        if (!instance.BecomePrimary()) return;
        var updates = AppUpdate.ForThisApp();
        if (!UpdateWorker.MayOpen(updates, args.Contains("--tray") ? Reopen.Hidden : Reopen.Normal)) return;
        var updated = updates.TakeResult();
        // The part that replaced the files may still be closing.
        _ = Task.Run(async () => { for (int turn = 0; turn < 20 && !updates.Clean(); turn++) await Task.Delay(500); });
        var library = new Library(Path.Combine(AppContext.BaseDirectory, "User"));
        string? news = null;
        Saving.Quietly(() => news = WhatsNew.Take(library, "", Version.Parse(AppInfo.Version)));
        WindowsAppearance.Initialize(library.Choices.Appearance);
        var genres = GenreCatalogue.Load();
        var countries = CountryCatalogue.Load();
        var startup = Startup.ForThisUser();
        if (!library.HasChoices)
        {
            using var setup = new SettingsDialog(library.Choices, genres, countries, firstRun: true) { ShowInTaskbar = true, StartPosition = FormStartPosition.CenterScreen };
            if (setup.ShowDialog() != DialogResult.OK || !Saving.Try(null, () => DailyNotice.Save(library, setup.Result, TimeProvider.System.GetLocalNow()))) return;
            startup.Set(setup.Result.StartWithWindows);
        }
        else startup.Repair(library.Choices.StartWithWindows);
        var http = new Http();
        var guide = new ArtistGuide(http, library, TimeProvider.System);
        var random = Random.Shared;
        var days = new DayService(library, new Picker(new MusicService(http), genres, random, countries, guide.Ai), genres, TimeProvider.System);
        using var window = new MainForm(new(library, genres, countries, days, new PreviewFinder(http, guide).Find, new PreviewPlayer(), startup, TimeProvider.System, updates,
            address => Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose(), Clipboard.SetText, () => Clipboard.GetText(), guide.About, guide.WhereToStart, guide.More),
            startHidden: args.Contains("--tray") && MainForm.StaysInTray(library.Choices));
        instance.Listen(window);
        window.Start();
        window.News = news;
        // What is new says already that it worked.
        if (news == null || updated?.Problem != null) window.TellUpdateResult(updated);
        Application.Run(window);
    }
}
