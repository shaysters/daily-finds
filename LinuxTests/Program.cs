using System.Diagnostics;
using System.Net;
using DailyFinds;

GLib.Global.ProgramName = Desktop.Id + ".tests";
Application.Init();
SynchronizationContext.SetSynchronizationContext(new GLib.GLibSynchronizationContext());
return LinuxTests.RunAll(args.FirstOrDefault() ?? System.IO.Path.GetTempPath());

namespace DailyFinds
{
    /// <summary>Nothing goes online in these tests.</summary>
    /// <summary>Answers only when told to.</summary>
    internal sealed class SlowWeb : HttpMessageHandler
    {
        internal TaskCompletionSource Answer = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c)
        {
            await Answer.Task.WaitAsync(c);
            return new(HttpStatusCode.NotFound);
        }
    }

    internal sealed class NoWeb : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    internal static class LinuxTests
    {
        private static string pictures = "";

        internal static int RunAll(string folder)
        {
            pictures = Directory.CreateDirectory(folder).FullName;
            int failed = 0;
            foreach (var (name, test) in new (string, Action)[]
            {
                (nameof(TheSyncWindowConnectsTwoCopies), TheSyncWindowConnectsTwoCopies), (nameof(TheSyncWindowIsReadWell), TheSyncWindowIsReadWell), (nameof(ASyncCodeIsMadeShownAndChanged), ASyncCodeIsMadeShownAndChanged), (nameof(WhatComesInIsShown), WhatComesInIsShown),
                (nameof(SetupAsksAboutSyncing), SetupAsksAboutSyncing), (nameof(LastChangesAreSentBeforeQuitting), LastChangesAreSentBeforeQuitting), (nameof(KeysStayOnThisComputer), KeysStayOnThisComputer),
                (nameof(TodayIsListed), TodayIsListed), (nameof(EverythingHasAName), EverythingHasAName), (nameof(KeysWork), KeysWork), (nameof(FindsCanBeSavedAndRemoved), FindsCanBeSavedAndRemoved),
                (nameof(AChangedRowKeepsThePlace), AChangedRowKeepsThePlace), (nameof(AFriendsFindIsAdded), AFriendsFindIsAdded), (nameof(NeverAgainAsksHowFar), NeverAgainAsksHowFar),
                (nameof(MenusForPicksAreFilled), MenusForPicksAreFilled), (nameof(SettingsCanBeChanged), SettingsCanBeChanged), (nameof(SettingsRefuseNothing), SettingsRefuseNothing),
                (nameof(LongListsCanBeSearchedAndTicked), LongListsCanBeSearchedAndTicked), (nameof(TheNeverAgainListCanBeEmptied), TheNeverAgainListCanBeEmptied), (nameof(ASoundPlaysAndStops), ASoundPlaysAndStops),
                (nameof(WhereToStartOpensAndCloses), WhereToStartOpensAndCloses), (nameof(TabMovesOn), TabMovesOn), (nameof(NamesKeepTheirSigns), NamesKeepTheirSigns), (nameof(PagesGoRound), PagesGoRound), (nameof(ClosingWaitsOnlyForTheNotification), ClosingWaitsOnlyForTheNotification), (nameof(AProblemIsSaidOnce), AProblemIsSaidOnce), (nameof(AskingTwiceForUpdatesIsAnswered), AskingTwiceForUpdatesIsAnswered), (nameof(OnlyOneCopyUsesAFolder), OnlyOneCopyUsesAFolder), (nameof(BoxesAnswerToKeys), BoxesAnswerToKeys), (nameof(OpeningAtLoginIsAFile), OpeningAtLoginIsAFile)
            })
            {
                // A box that never closes must not stop everything without a word.
                using var stuck = new Timer(_ => { Console.WriteLine($"FAIL {name}: still busy after a minute"); System.Environment.Exit(1); }, null, 60_000, Timeout.Infinite);
                try { test(); Console.WriteLine($"ok   {name}"); }
                catch (Exception error) { failed++; Console.WriteLine($"FAIL {name}: {error}"); }
            }
            Console.WriteLine(failed == 0 ? "All Linux tests passed." : $"{failed} Linux tests failed.");
            return failed == 0 ? 0 : 1;
        }

        // ---- Helpers ----

        private static void True(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
        private static void Same<T>(T expected, T found) => True(EqualityComparer<T>.Default.Equals(expected, found), $"Expected: {expected}\nFound: {found}");
        private static void Wait(double seconds = 0.15)
        {
            var until = Stopwatch.StartNew();
            while (until.Elapsed.TotalSeconds < seconds) { while (Application.EventsPending()) Application.RunIteration(false); Thread.Sleep(5); }
        }

        /// <summary>Real key presses, which go to whatever has the focus.</summary>
        private static void Press(string keys)
        {
            var start = new ProcessStartInfo("xdotool");
            foreach (string word in (string[])["key", "--clearmodifiers", keys]) start.ArgumentList.Add(word);
            using var pressing = Process.Start(start)!;
            while (!pressing.HasExited) Wait(0.02);
            Wait();
        }

        private static void Picture(string name)
        {
            Wait(0.3);
            using var taking = Process.Start("import", ["-window", "root", System.IO.Path.Combine(pictures, name + ".png")]);
            while (!taking.HasExited) Wait(0.02);
        }

        private sealed record App(TempFolder Folder, Services Services, MainWindow Main, List<string> Said, List<string> Opened, List<string> Copied) : IDisposable
        {
            public void Dispose() { Services.Close(); Main.Previews.Stop(); Ui.Gone(Main.Window); Ui.Finish(Main.Window); Wait(); Folder.Dispose(); }
        }

        private static App Open(Action<Library>? before = null, TimeProvider? clock = null, HttpMessageHandler? web = null)
        {
            var folder = new TempFolder();
            var services = new Services(folder.Path, web ?? new NoWeb(), clock, WifiPlaces.Here, GoogleApp.Of("1-a.apps.googleusercontent.com"));
            services.Library.SaveChoices(Choices.Default with { Platforms = ["YouTube", "Spotify"] });
            services.Library.AddDay(Sample.Day(services.Days.Today.ToString("yyyy-MM-dd"), Sample.Pick(PickKind.Song, "s", "Blue Song", "Anna"), Sample.Pick(PickKind.Artist, "a", "Bill", "Bill"), Sample.Pick(PickKind.Album, "l", "Long Album", "Carla")));
            before?.Invoke(services.Library);
            List<string> said = [], opened = [], copied = [];
            var main = new MainWindow(services, (_, _) => { })
            {
                Speak = said.Add, OpenAddress = address => { opened.Add(address.AbsoluteUri); return true; }, Copy = copied.Add,
                Tell = (title, text) => said.Add(title + ": " + text), Ask = (_, _, _) => true, Quit = () => said.Add("Quit"), Notify = (title, _) => { said.Add(title); return true; }
            };
            main.Open();
            main.GoToday();
            Wait();
            return new(folder, services, main, said, opened, copied);
        }

        /// <summary>Everything a screen reader can reach, as "role: name".</summary>
        private static IEnumerable<(string Role, string Name)> Parts(Atk.Object from)
        {
            string text = from.Name ?? "";
            if (text == "" && from.RefRelationSet() is var links)
                for (int at = 0; at < links.NRelations; at++)
                    if (links.GetRelation(at) is { RelationType: Atk.RelationType.LabelledBy, Target: var labels }) text = string.Join(" ", labels.Select(label => label.Name));
            yield return (from.Role.ToString(), text);
            // A long list is only looked at from the top.
            for (int at = 0; at < Math.Min(from.NAccessibleChildren, 40); at++)
                if (from.RefAccessibleChild(at) is { } child) foreach (var found in Parts(child)) yield return found;
        }

        private static void Named(Window window, string title)
        {
            // The menu inside a choice list has no name of its own. The list itself has one.
            var parts = Parts(window.Accessible).ToList();
            Console.WriteLine($"-- {title}, as Orca finds it");
            foreach (var (role, name) in parts.Where(part => part.Role is not ("Filler" or "Panel" or "Viewport" or "Separator" or "ScrollBar")).Take(70)) Console.WriteLine($"   {role}: {name}");
            string[] need = ["PushButton", "CheckBox", "ComboBox", "TreeTable", "Table", "Entry", "Text", "PageTab", "MenuItem"];
            var bare = parts.Where(part => need.Contains(part.Role) && part.Name == "").Select(part => part.Role).ToList();
            True(parts.Count > 5, title + " has nothing to find");
            True(bare.Count == 0, $"{title} has parts without a name: {string.Join(", ", bare)}");
        }

        // ---- Syncing ----

        private static void Until(Func<bool> done, string why)
        {
            for (int turn = 0; turn < 200 && !done(); turn++) Wait(0.05);
            True(done(), why);
        }

        private static void Pair(App one, App two)
        {
            string number = SyncLink.NewNumber();
            var showing = one.Services.Syncing.Wifi.Show(number, default);
            var typing = two.Services.Syncing.Wifi.Join(number, default);
            Until(() => showing.IsCompleted && typing.IsCompleted, "They did not connect");
            True(showing.IsCompletedSuccessfully && typing.IsCompletedSuccessfully, "" + showing.Exception + typing.Exception);
        }

        private static void TheSyncWindowConnectsTwoCopies()
        {
            using var one = Open(library => library.SaveFinds([new(Sample.Pick(id: "x", title: "From One"), new(2026, 12, 1), "")]));
            using var two = Open();
            // As the app does it while this window is open.
            one.Services.Harmless = two.Services.Harmless = true;
            var window = new SyncWindow(one.Services.Syncing, _ => true, [SyncWay.Wifi]) { Speak = one.Said.Add };
            Same(SyncPage.NoDevice, window.Texts.Single());
            // One shows the number in the real box, and the other types it in the real box.
            string number = "";
            SyncPeer? typed = null;
            GLib.Timeout.Add(300, () => { number = ConnectBox.Last!.Text; typed = null; var typing = two.Services.Syncing.Wifi.Join(number.Replace(" ", ""), default); typing.ContinueWith(done => typed = done.Result, TaskScheduler.FromCurrentSynchronizationContext()); return false; });
            var shown = window.ShowNumber();
            True(shown != null && number.Length == 11, "It was not connected: " + number);
            Until(() => typed != null, "The other one did not hear about it");
            window.Joined(shown);
            True(window.Texts.Single().Contains(", synced at ", StringComparison.Ordinal), window.Texts.Single());
            Until(() => two.Services.Library.Finds.Any(find => find.Pick.Title == "From One"), "The find did not come over");
            window.Ask = _ => true;
            var forgetting = window.Forget();
            Until(() => forgetting.IsCompleted, "It does not disconnect");
            Same(SyncPage.NoDevice, window.Texts.Single());
            True(one.Said[^1].EndsWith(" is disconnected.", StringComparison.Ordinal), one.Said[^1]);
            // What happened behind the browser is said on the way back, and only while it is still true.
            one.Said.Clear();
            Ui.Missed = "Old news";
            SyncWindow.SayMissed();
            Same(0, one.Said.Count);
            Ui.Missed = window.Status;
            SyncWindow.SayMissed();
            Same(window.Status, one.Said.Single());
            window.Closed();
        }

        private static void ASyncCodeIsMadeShownAndChanged()
        {
            Environment.SetEnvironmentVariable("DAILYFINDS_SERVICE", "http://127.0.0.1:1/");
            var shelf = new PretendShelf();
            using var one = Open(library => library.SaveFinds([new(Sample.Pick(id: "x", title: "From One"), new(2026, 12, 1), "")]), web: shelf.Door());
            using var two = Open(web: shelf.Door());
            Environment.SetEnvironmentVariable("DAILYFINDS_SERVICE", null);
            one.Services.Harmless = two.Services.Harmless = true;
            string copied = "";
            List<string> shown = [];
            bool over = false;
            var window = new SyncWindow(one.Services.Syncing, _ => true, []) { Speak = one.Said.Add, Copy = text => copied = text, Ask = _ => true, Choose = (_, _, _) => true };
            // The real box comes up, is looked at, copied from and closed.
            GLib.Timeout.Add(300, () => { if (ConnectBox.Last is { IsOpen: true } box) { shown.Add(box.Text); Named(box.Window, "Code"); box.OpenPage(); box.Window.Respond(ResponseType.Cancel); } return !over; });
            var making = window.MakeOrShowCode();
            Until(() => making.IsCompleted && shown.Count == 1, "The code was not shown: " + window.Status);
            True(System.Text.RegularExpressions.Regex.IsMatch(copied, @"^\d{5}( \d{5}){5}$"), "Copied: " + copied);
            True(one.Said.Contains(SyncPage.CodeCopied), "It does not say that it is copied");
            Named(window.Window, "Sync");
            var typing = two.Services.Syncing.TypeCode(shown[0], default);
            Until(() => typing.IsCompleted, "It does not connect");
            True(typing.IsCompletedSuccessfully && two.Services.Library.Finds.Any(find => find.Pick.Title == "From One"), "The find did not come over: " + typing.Exception);
            var changing = window.ChangeCode();
            Until(() => changing.IsCompleted && shown.Count == 2, "The code was not changed: " + window.Status);
            True(shown[0] != shown[1], "The code stayed the same");
            var stopping = window.DisconnectCode();
            Until(() => stopping.IsCompleted, "It does not disconnect");
            Same("Your sync code is disconnected, and the copy is deleted.", window.Status);
            over = true;
            window.Closed();
        }

        private static void TheSyncWindowIsReadWell()
        {
            using var app = Open();
            string? opened = null;
            var window = new SyncWindow(app.Services.Syncing, page => { opened = page.Host; return true; }, [SyncWay.Google, SyncWay.Dropbox, SyncWay.Wifi]) { Speak = app.Said.Add };
            int step = 0;
            List<string> boxes = [];
            GLib.Timeout.Add(700, () =>
            {
                if (step++ < 2)
                {
                    var box = ConnectBox.Last!;
                    boxes.Add(box.Window.Title);
                    Picture("sync-connect-" + step);
                    Named(box.Window, box.Window.Title);
                    if (step == 1) _ = box.Try(); else box.OpenPage();
                    Until(() => opened != null, "The browser was not opened");
                    boxes.Add(opened!);
                    opened = null;
                    box.Window.Respond(ResponseType.Cancel);
                    return true;
                }
                Until(() => window.Status == SyncPage.WifiNext, "The next step was not said: " + window.Status);
                Picture("sync");
                Named(window.Window, "Sync");
                window.OpenPrivacy();
                True(opened == AppInfo.Privacy.Host && window.Status == SyncPage.ReadPrivacy(_ => true), "The privacy policy was not opened: " + window.Status);
                window.Window.Respond(ResponseType.Accept);
                return false;
            });
            window.Run();
            Same("Connect Google, accounts.google.com, Connect Dropbox, www.dropbox.com", string.Join(", ", boxes));
            var typing = ConnectBox.TypeNumber(app.Services.Syncing, app.Said.Add);
            GLib.Timeout.Add(300, () => { typing.Text = "12"; typing.Window.Respond(ResponseType.Accept); GLib.Timeout.Add(300, () => { typing.Window.Respond(ResponseType.Cancel); return false; }); return false; });
            True(!typing.Run(), "It says it is connected");
            Same("The number has 6 digits.", typing.Status);
        }

        private static void WhatComesInIsShown()
        {
            using var one = Open(library => library.SaveFinds([new(Sample.Pick(id: "x", title: "From One"), new(2026, 12, 1), "")]));
            using var two = Open();
            Press("ctrl+2");
            True(two.Main.Current == two.Main.Finds, "Not on Finds");
            Pair(one, two);
            Until(() => two.Main.Finds.Entries.Any(entry => entry.Text.Contains("From One", StringComparison.Ordinal)), "The list still shows the old finds");
            // While a box is open that saves what it showed, nothing comes in under it.
            one.Services.Library.SaveFinds([.. one.Services.Library.Finds, new(Sample.Pick(id: "y", title: "Later"), new(2026, 12, 2), "")]);
            bool early = false;
            GLib.Timeout.Add(200, () => { _ = one.Services.Syncing.Now(false); Wait(1.5); early = two.Services.Library.Finds.Any(find => find.Pick.Title == "Later"); Ui.Box!.Respond(ResponseType.Accept); return false; });
            Ui.Show("A box", "It is open.");
            True(!early, "It was changed under an open box");
            Until(() => two.Services.Library.Finds.Any(find => find.Pick.Title == "Later"), "It never came in after the box");
        }

        private static void SetupAsksAboutSyncing()
        {
            using var app = Open();
            using var setup = Shown(new(app.Services, Choices.Default, true), 7);
            Same("Sync", setup.Tabs.GetTabLabelText(setup.Tabs.CurrentPageWidget));
            Named(setup.Window, "Setup, Sync");
            Picture("setup-sync");
            Same(0, setup.SyncResult.Count);
            Click(setup, "My Dropbox");
            Click(setup, "The same Wi-Fi, without an account");
            Same("Dropbox,Wifi", string.Join(",", setup.SyncResult));
            using var later = Shown(new(app.Services, app.Services.Library.Choices, false));
            Same(7, later.Tabs.NPages);
        }

        private static void LastChangesAreSentBeforeQuitting()
        {
            using var one = Open();
            using var two = Open();
            Pair(one, two);
            var starting = one.Services.Syncing.Start();
            Until(() => starting.IsCompleted, "It does not start");
            one.Services.Library.SaveFinds([new(Sample.Pick(id: "z", title: "Last"), new(2026, 12, 3), "")]);
            True(one.Services.Syncing.Waiting, "Nothing waits to be sent");
            True(one.Main.SendLast(), "It came back");
            True(!one.Main.Window.Visible && !one.Services.Syncing.Waiting, "It was not sent");
            True(two.Services.Library.Finds.Any(find => find.Pick.Title == "Last"), "The other one does not have it");
        }

        private static void KeysStayOnThisComputer()
        {
            using var folder = new TempFolder();
            var vault = Services.Vault(folder.Path);
            vault.Change(ways => ways with { Dropbox = "very secret" });
            Same("very secret", Services.Vault(folder.Path).Ways.Dropbox);
            True(!File.ReadAllText(folder.File("SyncKeys.json")).Contains("secret", StringComparison.Ordinal), "The key can be read");
            Same(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, OperatingSystem.IsWindows() ? 0 : File.GetUnixFileMode(folder.Path));
        }

        // ---- The main window ----

        private static void TodayIsListed()
        {
            using var app = Open();
            Same(4, app.Main.Today.Entries.Count);
            True(app.Main.Today.Entries[0].Text.Contains("Blue Song", StringComparison.Ordinal), app.Main.Today.Entries[0].Text);
            Same("Blue Song", app.Main.Today.Selected!.Pick!.Title);
            True(app.Main.Today.Details.Contains("dream pop", StringComparison.Ordinal), app.Main.Today.Details);
            True(app.Main.Window.Focus == app.Main.Today.List, "The list does not have the focus: " + app.Main.Window.Focus);
            Press("Down");
            Same("Bill", app.Main.Today.Selected!.Pick!.Title);
            app.Main.Say("The status line is here.");
            Picture("main");
        }

        private static void EverythingHasAName()
        {
            using var app = Open(library => library.SaveFinds([new(Sample.Pick(), new(2026, 12, 1), "note")]));
            Named(app.Main.Window, "Today");
            var words = Parts(app.Main.Today.List.Accessible).Select(part => part.Name).ToList();
            True(words.Any(text => text.Contains("Blue Song", StringComparison.Ordinal)), "The song is not in the list for Orca: " + string.Join(" / ", words));
            Press("ctrl+2");
            Named(app.Main.Window, "Finds");
            Picture("finds");
            Press("ctrl+3");
            Named(app.Main.Window, "History");
            using var settings = Shown(new(app.Services, app.Services.Library.Choices, false));
            for (int page = 0; page < settings.Tabs.NPages; page++)
            {
                settings.Tabs.CurrentPage = page;
                Picture("settings-" + (page + 1));
                Named(settings.Window, "Settings, " + settings.Tabs.GetTabLabelText(settings.Tabs.GetNthPage(page)));
            }
        }

        /// <summary>The settings as they are when open, without waiting for an answer.</summary>
        private static SettingsWindow Shown(SettingsWindow settings, int page = 0)
        {
            settings.Window.ContentArea.ShowAll();
            settings.Window.Show();
            settings.Tabs.CurrentPage = page;
            Wait(0.4);
            return settings;
        }

        private static void KeysWork()
        {
            using var app = Open();
            var window = app.Main.Window;
            Press("ctrl+o");
            Same(1, app.Opened.Count);
            Same("Searching YouTube.", app.Main.Status);
            Press("ctrl+p");
            Same(2, app.Opened.Count);
            Press("ctrl+shift+c");
            True(app.Copied.Single().Contains("Blue Song", StringComparison.Ordinal), app.Copied.Single());
            Press("ctrl+2");
            Same("Finds", app.Main.Current.Title);
            Press("ctrl+3");
            Same("History", app.Main.Current.Title);
            Press("ctrl+1");
            Same("Today", app.Main.Current.Title);
            Press("ctrl+4");
            True(app.Said[^1].StartsWith("Your music journey", StringComparison.Ordinal), app.Said[^1]);
            Press("ctrl+f");
            Same("Finds", app.Main.Current.Title);
            True(window.Focus is SearchEntry, "The search field does not have the focus");
            Press("ctrl+1");
            // Return looks for a preview. Nothing is online here, so it says so, and the second Return opens the full song.
            Press("Return");
            for (int wait = 0; wait < 100 && !app.Main.Status.StartsWith("No preview", StringComparison.Ordinal) && !app.Main.Status.StartsWith("The preview", StringComparison.Ordinal); wait++) Wait();
            Console.WriteLine("     Return said: " + app.Main.Status);
            True(app.Main.Status != "" && app.Main.Previews.Id == null, "Still looking: " + app.Main.Status);
        }

        private static void FindsCanBeSavedAndRemoved()
        {
            using var app = Open();
            app.Main.AskNote = (_, _) => "lovely";
            Press("ctrl+s");
            Same("Saved to Finds.", app.Said[^1]);
            Same("lovely", app.Services.Library.Finds.Single().Note);
            Press("ctrl+2");
            Same("Blue Song", app.Main.Finds.Selected!.Pick!.Title);
            Press("Delete");
            Same(0, app.Services.Library.Finds.Count);
            Same("Removed.", app.Said[^1]);
            True(app.Main.Finds.Entries[0].Text.StartsWith("Nothing is saved yet", StringComparison.Ordinal), app.Main.Finds.Entries[0].Text);
        }

        private static void AChangedRowKeepsThePlace()
        {
            using var app = Open(library => library.SaveFinds([new(Sample.Pick(id: "1", title: "One"), new(2026, 12, 1), ""), new(Sample.Pick(id: "2", title: "Two"), new(2026, 12, 2), ""), new(Sample.Pick(id: "3", title: "Three"), new(2026, 12, 3), "")]));
            Press("ctrl+2");
            app.Main.Finds.Select(1);
            app.Services.Library.SaveFinds(app.Services.Library.Finds.Select(find => find.Pick.Id == "2" ? find with { Note = "new" } : find));
            app.Main.ShowFinds();
            Same("Two", app.Main.Finds.Selected!.Pick!.Title);
            // A new one on top moves the row, not the reader.
            app.Services.Library.SaveFinds(app.Services.Library.Finds.Append(new(Sample.Pick(id: "4", title: "Four"), new(2026, 12, 4), "")));
            app.Main.ShowFinds();
            Same("Two", app.Main.Finds.Selected!.Pick!.Title);
        }

        private static void AFriendsFindIsAdded()
        {
            using var app = Open();
            app.Main.AskSend = (_, _, _) => ("Try this", "Shay");
            Press("ctrl+shift+f");
            string message = app.Copied.Single();
            app.Main.Paste = () => message;
            Press("ctrl+shift+v");
            var find = app.Services.Library.Finds.Single();
            Same("Shay", find.From);
            Same("Try this", find.Note);
            app.Main.Paste = () => "Hello";
            Press("ctrl+shift+v");
            True(app.Said[^1].Contains("No find was found", StringComparison.Ordinal), app.Said[^1]);
        }

        private static void NeverAgainAsksHowFar()
        {
            using var app = Open();
            app.Main.AskBlock = pick =>
            {
                var form = new Dialogs.NeverForm(pick);
                Same(3, form.What.Model.IterNChildren());
                True(!form.Collaborations.Sensitive, "Collaborations are only for artists");
                form.What.Active = 1;
                form.Collaborations.Active = true;
                return form.Chosen;
            };
            Press("ctrl+b");
            var block = app.Services.Library.Blocks.Single();
            Same(BlockTarget.Artist, block.Target);
            True(block.Wider, "The box was not kept");
            Same(4, app.Main.Today.Entries.Count);
        }

        private static void MenusForPicksAreFilled()
        {
            using var app = Open();
            using var shops = new Menu();
            app.Main.FillBuying(shops);
            True(shops.Children.Length > 5 && shops.Children.All(item => ((MenuItem)item).Label != ""), "Too few shops");
            using var platforms = new Menu();
            app.Main.FillPlatforms(platforms);
            True(platforms.Children.Length >= 2, "Too few platforms");
            True(shops.Children.Concat(platforms.Children).All(item => !((MenuItem)item).Label.Contains('&')), "Windows menu marks are left");
            app.Main.Donate();
            Same("https://www.paypal.com/paypalme/shaysters", app.Opened.Single());
            string help = MainWindow.KeyboardHelp;
            True(!help.Contains("Command", StringComparison.Ordinal), "Mac keys in the help");
        }

        // ---- Settings ----

        private static IEnumerable<Widget> Inside(Widget from) => from is Container box ? box.Children.SelectMany(Inside).Prepend(from) : [from];

        private static void Click(SettingsWindow settings, string name)
        {
            var button = Inside(settings.Window.ContentArea).OfType<Button>().FirstOrDefault(button => button.Label?.Replace("_", "") == name) ?? throw new InvalidOperationException("No button called " + name);
            button.Click();
            Wait(0.05);
        }

        private static void SettingsCanBeChanged()
        {
            using var app = Open();
            using var settings = Shown(new(app.Services, app.Services.Library.Choices, false) { OfferLogin = () => true });
            Click(settings, "An album");
            settings.Tabs.CurrentPage = 3;
            Click(settings, "Before 1950");
            settings.Tabs.CurrentPage = 5;
            Click(settings, "YouTube");
            settings.Tabs.CurrentPage = 6;
            Click(settings, "Show a notification when the day's new picks come");
            var result = settings.Result;
            Same("Song,Artist", string.Join(",", result.Kinds));
            True(!result.Eras.Contains(0) && result.Eras.Contains(1950), "The era was not kept");
            Same("Spotify", result.DefaultPlatform);
            True(result.Notify && result.StartWithWindows, "The notification was not kept");
            True(result.AllGenres && result.AllCountries, "Every genre should still be ticked");
            Same(0, SettingsWindow.Wrapped(6, false, 7));
            Same(6, SettingsWindow.Wrapped(0, true, 7));
        }

        private static void SettingsRefuseNothing()
        {
            using var app = Open();
            string? refused = null;
            using var settings = Shown(new(app.Services, app.Services.Library.Choices, false) { Refuse = text => refused = text });
            settings.Tabs.CurrentPage = 1;
            Click(settings, "Untick All Genres");
            settings.Tabs.CurrentPage = 4;
            settings.Accept();
            Same("Choose at least one genre.", refused);
            Same(1, settings.Tabs.CurrentPage);
        }

        private static void LongListsCanBeSearchedAndTicked()
        {
            using var app = Open();
            using var settings = Shown(new(app.Services, app.Services.Library.Choices with { AllGenres = false, GenreIds = [] }, false));
            settings.Tabs.CurrentPage = 1;
            var said = new List<string>();
            settings.Genres.Speak = said.Add;
            settings.Genres.Search("shoegaze");
            Same("shoegaze", settings.Genres.Shown[0].Item.Name.ToLowerInvariant());
            settings.Genres.List.GrabFocus();
            Press("space");
            True(said.Single().StartsWith("Ticked.", StringComparison.Ordinal), said.Single());
            True(settings.Result.GenreIds.Contains(settings.Genres.Shown[0].Item.Id), "The genre was not kept");
            Same(0, settings.Genres.Row);
            Press("space");
            Same(0, settings.Result.GenreIds.Count);
        }

        private static void TheNeverAgainListCanBeEmptied()
        {
            using var folder = new TempFolder();
            var library = new Library(folder.Path);
            library.SaveBlocks([new(BlockTarget.Artist, "1", "One"), new(BlockTarget.Genre, "2", "Two")]);
            var list = new BlockedWindow(library);
            Same(2, list.Rows);
            list.Remove();
            Same("Two", library.Blocks.Single().Name);
            list.Remove();
            Same(0, library.Blocks.Count);
            Same(1, list.Rows);
        }

        private static void WhereToStartOpensAndCloses()
        {
            using var app = Open();
            Press("ctrl+t");
            var sheet = app.Main.Starting!;
            True(sheet != null, "It did not open");
            for (int wait = 0; wait < 100 && sheet!.Page.Entries[0].Text.StartsWith("Looking", StringComparison.Ordinal); wait++) Wait();
            Console.WriteLine("     It said: " + sheet!.Page.Entries[0].Text);
            Named(sheet.Window, "Where to start");
            Picture("where-to-start");
            sheet.Close();
            for (int wait = 0; wait < 30 && app.Main.Starting != null; wait++) Wait();
            True(app.Main.Starting == null, "It did not close");
            Press("ctrl+2");
            Same("Finds", app.Main.Current.Title);
        }

        private static void TabMovesOn()
        {
            using var app = Open();
            Press("Tab");
            True(app.Main.Window.Focus is TextView, "Tab went to " + app.Main.Window.Focus);
            Press("Tab");
            True(app.Main.Window.Focus is not TextView, "Tab does not leave the details");
        }

        private static void NamesKeepTheirSigns()
        {
            var form = new Dialogs.NeverForm(Sample.Pick() with { Title = "You & Me" });
            True(form.What.ActiveText.Contains("You & Me", StringComparison.Ordinal), form.What.ActiveText);
            using var app = Open();
            using var settings = Shown(new(app.Services, app.Services.Library.Choices, false));
            settings.Tabs.CurrentPage = 1;
            settings.Genres.Search("r&b");
            Wait();
            string first = TickPage.Name(settings.Genres.Shown[0]);
            True(first.Contains('&'), first);
            // Return in the search goes to the list. It must not press Save.
            settings.Genres.SearchField.GrabFocus();
            Press("Return");
            True(settings.Window.Focus == settings.Genres.List, "Return went to " + settings.Window.Focus);
            True(settings.Window.Visible, "Return closed the settings");
        }

        /// <summary>A second of silence, so nothing is heard.</summary>
        private static void ASoundPlaysAndStops()
        {
            using var sound = new MemoryStream();
            using var write = new BinaryWriter(sound);
            const int rate = 8000;
            write.Write("RIFF"u8); write.Write(36 + rate); write.Write("WAVEfmt "u8); write.Write(16); write.Write((short)1); write.Write((short)1);
            write.Write(rate); write.Write(rate); write.Write((short)1); write.Write((short)8); write.Write("data"u8); write.Write(rate);
            write.Write(Enumerable.Repeat((byte)128, rate).ToArray());
            using var app = Open();
            app.Main.Previews.Silent = true;
            var starting = app.Main.Previews.Start(sound.ToArray(), CancellationToken.None);
            for (int wait = 0; wait < 60 && !starting.IsCompleted; wait++) Wait(0.05);
            True(starting.IsCompleted && starting.Result == null, "It did not play: " + (starting.IsCompleted ? starting.Result : "still starting"));
            True(app.Main.Previews.Sounding, "It is not playing");
            // The sound is one second long, and closes by itself.
            Wait(3);
            True(!app.Main.Previews.Sounding, "It did not notice the end");
            starting = app.Main.Previews.Start("not a sound"u8.ToArray(), CancellationToken.None);
            for (int wait = 0; wait < 60 && !starting.IsCompleted; wait++) Wait(0.05);
            Same(Previews.NoPlayer, starting.IsCompleted ? starting.Result : "still starting");
            app.Main.Previews.Stop();
            True(!app.Main.Previews.Sounding, "It did not stop");
        }

        private static void PagesGoRound()
        {
            using var app = Open();
            Press("ctrl+Tab");
            Same("Finds", app.Main.Current.Title);
            Press("ctrl+shift+Tab");
            Press("ctrl+shift+Tab");
            Same("History", app.Main.Current.Title);
            Press("ctrl+Tab");
            Same("Today", app.Main.Current.Title);
        }

        private static void ClosingWaitsOnlyForTheNotification()
        {
            using var app = Open();
            Press("ctrl+w");
            Same("Quit", app.Said[^1]);
            app.Services.Library.SaveChoices(app.Services.Library.Choices with { Notify = true });
            app.Said.Clear();
            // Cancel leaves everything as it is.
            app.Main.AskClosing = Dialogs.Closing;
            InBox(() => { Picture("closing"); Press("Escape"); });
            Press("ctrl+w");
            True(app.Main.Window.Visible && app.Said.Count == 0, "Cancel closed the window");
            // The first answer is to close fully.
            InBox(() => { Press("Return"); });
            Press("ctrl+w");
            Same("Quit", app.Said.Single());
            app.Said.Clear();
            InBox(() => { Press("alt+r"); Press("alt+k"); });
            Press("ctrl+w");
            True(!app.Main.Window.Visible && app.Said.Count == 0, "It did not keep running");
            Same(OnClose.KeepRunning, app.Services.Library.Choices.Closing);
            app.Main.Open();
            Wait(0.4);
            app.Main.AskClosing = () => throw new InvalidOperationException("Asked again");
            app.Services.Library.SaveChoices(app.Services.Library.Choices with { Closing = OnClose.KeepRunning });
            app.Said.Clear();
            Press("ctrl+w");
            True(!app.Main.Window.Visible, "It did not wait in the background");
            True(app.Said.Count == 0, "It told someone what they had just chosen");
            app.Main.Open();
            Wait(0.4);
            True(app.Main.Window.Visible && app.Main.Window.Focus == app.Main.Today.List, "It did not come back");
        }

        /// <summary>Does something once a box has opened and has the keys.</summary>
        private static void InBox(Action act) => GLib.Timeout.Add(100, () =>
        {
            if (Ui.Box is not { IsActive: true }) return true;
            GLib.Timeout.Add(300, () => { act(); return false; });
            return false;
        });

        /// <summary>The boxes themselves, which the other tests answer without opening.</summary>
        private static void BoxesAnswerToKeys()
        {
            using var app = Open();
            app.Main.AskNote = Dialogs.Note;
            InBox(() => { Press("n"); Press("i"); Press("Return"); });
            app.Main.SaveFind();
            Same("ni", app.Services.Library.Finds.Single().Note);
            InBox(() => { Press("Escape"); });
            Same(null, Dialogs.Never(Sample.Pick()));
            InBox(() => { Picture("reading"); Press("Return"); });
            Ui.Show("Keyboard commands", MainWindow.KeyboardHelp);
            InBox(() => { Press("Return"); });
            using var settings = new SettingsWindow(app.Services, app.Services.Library.Choices, false);
            True(settings.Run() != null, "Enter did not save the settings");
            InBox(() => { Press("Escape"); });
            using var again = new SettingsWindow(app.Services, app.Services.Library.Choices, false);
            True(again.Run() == null, "Escape did not cancel the settings");
        }

        private static void OpeningAtLoginIsAFile()
        {
            True(!File.Exists(Desktop.LoginFile), "This computer already has the file");
            Same("You &amp; Me &lt;live&gt;", Desktop.Escaped("You & Me <live>"));
            Desktop.OpenAtLogin(true);
            string text = File.ReadAllText(Desktop.LoginFile);
            using (var app = Open())
            {
                using var ticked = new SettingsWindow(app.Services, app.Services.Library.Choices with { StartWithWindows = true }, false);
                True(ticked.Next.StartWithWindows, "The box is not ticked");
                Desktop.OpenAtLogin(false);
                using var gone = new SettingsWindow(app.Services, app.Services.Library.Choices with { StartWithWindows = true }, false);
                True(!gone.Next.StartWithWindows, "The box is ticked without the file");
            }
            True(text.Contains("--background", StringComparison.Ordinal) && !File.Exists(Desktop.LoginFile), text);
        }

        private sealed class Later : TimeProvider
        {
            internal DateTimeOffset Now = DateTimeOffset.UtcNow;
            public override DateTimeOffset GetUtcNow() => Now;
        }

        private static void AProblemIsSaidOnce()
        {
            var clock = new Later();
            using var app = Open(clock: clock);
            var today = app.Services.Days.Today;
            app.Services.Library.SavePrepared(new(app.Services.Days.Fingerprint(), Sample.Day(today.AddDays(1).ToString("yyyy-MM-dd"), Sample.Pick(PickKind.Song, "n", "New Song", "Dora"), Sample.Pick(PickKind.Artist, "o", "Olga", "Olga"), Sample.Pick(PickKind.Album, "p", "New Album", "Petra"))));
            clock.Now = clock.Now.AddDays(1);
            app.Said.Clear();
            // Nothing can be saved over a folder with the same name.
            string file = app.Folder.File("Days.json"), aside = file + ".aside";
            File.Move(file, aside);
            Directory.CreateDirectory(file);
            for (int turn = 0; turn < 3; turn++) app.Main.AnnounceNewDay();
            Wait();
            True(app.Said.Count == 1 && !app.Said[0].Contains("ew picks"), string.Join(" | ", app.Said));
            Directory.Delete(file);
            File.Move(aside, file);
            app.Main.AnnounceNewDay();
            Wait();
            True(app.Said[^1].Contains("ew picks"), string.Join(" | ", app.Said));
        }

        private static void AskingTwiceForUpdatesIsAnswered()
        {
            var web = new SlowWeb();
            using var app = Open(web: web);
            _ = app.Main.CheckForUpdates(false);
            app.Said.Clear();
            _ = app.Main.CheckForUpdates(true);
            Same("Already checking for updates.", app.Said.FirstOrDefault());
            web.Answer.SetResult();
            Wait();
        }

        private static void OnlyOneCopyUsesAFolder()
        {
            using var folder = new TempFolder();
            var first = Desktop.Alone(folder.Path);
            True(first != null, "The first copy was refused");
            True(Desktop.Alone(folder.Path) == null, "A second copy got in");
            first!.Dispose();
            using var next = Desktop.Alone(folder.Path);
            True(next != null, "It stayed closed after the first one ended");
        }
    }
}
