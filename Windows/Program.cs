using System.Diagnostics;
using System.Security.Cryptography;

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
        string user = Path.Combine(AppContext.BaseDirectory, "User");
        var languages = Languages.All(Path.Combine(AppContext.BaseDirectory, Languages.Folder));
        if (Languages.Chosen(user, languages) is { } chosen) Words.Use(chosen);
        if (UpdateWorker.Run(args)) return;
        using var instance = new SingleInstance();
        if (!instance.BecomePrimary()) return;
        var updates = AppUpdate.ForThisApp();
        if (!UpdateWorker.MayOpen(updates, args.Contains("--tray") ? Reopen.Hidden : Reopen.Normal)) return;
        var updated = updates.TakeResult();
        // The part that replaced the files may still be closing.
        _ = Task.Run(async () => { for (int turn = 0; turn < 20 && !updates.Clean(); turn++) await Task.Delay(500); });
        var library = new Library(user);
        string? news = null;
        Saving.Quietly(() => news = WhatsNew.Take(library, "", Version.Parse(AppInfo.Version)));
        WindowsAppearance.Initialize(library.Choices.Appearance);
        var genres = GenreCatalogue.Load();
        var countries = CountryCatalogue.Load();
        var startup = Startup.ForThisUser();
        IReadOnlyList<SyncWay> firstSync = [];
        var google = GoogleApp.BuiltIn();
        if (!library.HasChoices)
        {
            if (languages.Count > 1 && Languages.Chosen(user, languages) == null)
            {
                using var question = new LanguageDialog(languages, Languages.Suggested(languages, System.Globalization.CultureInfo.CurrentUICulture));
                if (question.ShowDialog() != DialogResult.OK || !Saving.Try(null, () => Languages.Choose(user, question.Chosen))) return;
                Words.Use(question.Chosen);
            }
            using var setup = new SettingsDialog(library.Choices, genres, countries, firstRun: true, googleWorks: google != null, codeWorks: CodeSync.Service != null) { ShowInTaskbar = true, StartPosition = FormStartPosition.CenterScreen };
            if (setup.ShowDialog() != DialogResult.OK || !Saving.Try(null, () => DailyNotice.Save(library, setup.Result, TimeProvider.System.GetLocalNow()))) return;
            startup.Set(setup.Result.StartWithWindows);
            firstSync = setup.SyncResult;
        }
        else startup.Repair(library.Choices.StartWithWindows);
        var http = new Http();
        var guide = new ArtistGuide(http, library, TimeProvider.System);
        var random = Random.Shared;
        var days = new DayService(library, new Picker(new MusicService(http), genres, random, countries, guide.Ai), genres, TimeProvider.System);
        // Only this Windows account can open the keys again.
        var vault = new SyncVault(user, bytes => ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser), bytes => ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
        MainForm? main = null;
        using var syncing = new Syncing(library, days, vault, (work, whenFree) => main!.OnWindow(work, whenFree), Environment.MachineName, TimeProvider.System,
            Environment.GetEnvironmentVariable("DAILYFINDS_ONLY_HERE") == "1" ? WifiPlaces.Here : null, google: google, codes: CodeSync.Service);
        using var window = main = new MainForm(new(library, genres, countries, days, new PreviewFinder(http, guide).Find, new PreviewPlayer(), startup, TimeProvider.System, updates,
            address => Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose(), Clipboard.SetText, () => Clipboard.GetText(), guide.About, guide.WhereToStart, guide.More, syncing),
            startHidden: args.Contains("--tray") && MainForm.StaysInTray(library.Choices)) { FirstSync = firstSync };
        instance.Listen(window);
        window.Start();
        window.Languages = languages;
        window.News = news;
        if (Words.Now.Problems.Count > 0) window.BeginInvoke(() => window.Tell(Words.Of("Mistakes in the translation file"), string.Join("\n", Words.Now.Problems)));
        // What is new says already that it worked.
        if (news == null || updated?.Problem != null) window.TellUpdateResult(updated);
        Application.Run(window);
    }
}
