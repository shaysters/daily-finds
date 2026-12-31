using System.Net;
using DailyFinds;

NSApplication.Init();
NSApplication.SharedApplication.ActivationPolicy = NSApplicationActivationPolicy.Regular;
NSApplication.SharedApplication.FinishLaunching();
return MacTests.RunAll(args.FirstOrDefault() ?? Path.GetTempPath());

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

    internal static class MacTests
    {
        private static string pictures = "";

        internal static int RunAll(string folder)
        {
            pictures = Directory.CreateDirectory(folder).FullName;
            int failed = 0;
            foreach (var (name, test) in new (string, Action)[]
            {
                (nameof(TheSyncWindowConnectsTwoCopies), TheSyncWindowConnectsTwoCopies), (nameof(TheSyncWindowIsReadWell), TheSyncWindowIsReadWell), (nameof(ASyncCodeIsMadeShownAndChanged), ASyncCodeIsMadeShownAndChanged), 
                (nameof(SetupAsksAboutSyncing), SetupAsksAboutSyncing), (nameof(KeysStayOnThisComputer), KeysStayOnThisComputer),
                (nameof(TodayIsListed), TodayIsListed), (nameof(EverythingHasAName), EverythingHasAName), (nameof(KeysWork), KeysWork), (nameof(FindsCanBeSavedAndRemoved), FindsCanBeSavedAndRemoved),
                (nameof(AChangedRowKeepsThePlace), AChangedRowKeepsThePlace), (nameof(AFriendsFindIsAdded), AFriendsFindIsAdded), (nameof(NeverAgainAsksHowFar), NeverAgainAsksHowFar),
                (nameof(MenusForPicksAreFilled), MenusForPicksAreFilled), (nameof(SettingsCanBeChanged), SettingsCanBeChanged), (nameof(SettingsRefuseNothing), SettingsRefuseNothing),
                (nameof(LongListsCanBeSearchedAndTicked), LongListsCanBeSearchedAndTicked), (nameof(TheNeverAgainListCanBeEmptied), TheNeverAgainListCanBeEmptied), (nameof(ASoundPlaysAndStops), ASoundPlaysAndStops),
                (nameof(WhereToStartOpensAndCloses), WhereToStartOpensAndCloses), (nameof(TabMovesOn), TabMovesOn), (nameof(NamesKeepTheirSigns), NamesKeepTheirSigns), (nameof(ClosingIsAChoice), ClosingIsAChoice), (nameof(AProblemIsSaidOnce), AProblemIsSaidOnce), (nameof(AskingTwiceForUpdatesIsAnswered), AskingTwiceForUpdatesIsAnswered),
                // On GitHub's Intel Mac, Apple's own icon service can hang here, so nothing comes after it.
                (nameof(EscapeIsTheCarefulAnswer), EscapeIsTheCarefulAnswer), (nameof(WhatComesInIsShown), WhatComesInIsShown)
            })
            {
                // A box that never closes must not stop everything without a word.
                using var stuck = new Timer(_ => { Console.WriteLine($"FAIL {name}: still busy after a minute"); System.Environment.Exit(1); }, null, 60_000, Timeout.Infinite);
                try { test(); Console.WriteLine($"ok   {name}"); }
                catch (Exception error) { failed++; Console.WriteLine($"FAIL {name}: {error}"); }
            }
            Console.WriteLine(failed == 0 ? "All Mac tests passed." : $"{failed} Mac tests failed.");
            return failed == 0 ? 0 : 1;
        }

        // ---- Helpers ----

        private static void True(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
        private static void Same<T>(T expected, T found) => True(EqualityComparer<T>.Default.Equals(expected, found), $"Expected: {expected}\nFound: {found}");
        private static void Wait(double seconds = 0.1) => NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(seconds));

        private static NSEvent Key(NSWindow window, string text, ushort code, NSEventModifierMask with = 0) =>
            NSEvent.KeyEvent(NSEventType.KeyDown, CGPoint.Empty, with, NSProcessInfo.ProcessInfo.SystemUptime, window.WindowNumber, null!, text, text, false, code);

        /// <summary>Presses a key the way the Mac hands it to a program: the menus first, then what has the focus.</summary>
        private static void Press(NSWindow window, string text, ushort code, NSEventModifierMask with = 0)
        {
            var key = Key(window, text, code, with);
            if (with == 0 || !NSApplication.SharedApplication.MainMenu!.PerformKeyEquivalent(key) && !window.PerformKeyEquivalent(key)) window.SendEvent(key);
            Wait();
        }

        private static void Command(NSWindow window, string key, bool shift = false) => Press(window, key, 0, NSEventModifierMask.CommandKeyMask | (shift ? NSEventModifierMask.ShiftKeyMask : 0));

        private static void Picture(NSWindow window, string name)
        {
            window.OrderFront(null);
            window.DisplayIfNeeded();
            Wait(0.3);
            var view = window.ContentView!;
            if (view.BitmapImageRepForCachingDisplayInRect(view.Bounds) is not { } image) return;
            view.CacheDisplay(view.Bounds, image);
            image.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary())?.Save(NSUrl.FromFilename(Path.Combine(pictures, name + ".png")), true);
        }

        private sealed record App(TempFolder Folder, Services Services, MainWindow Main, List<string> Said, List<string> Opened, List<string> Copied) : IDisposable
        {
            public void Dispose() { Services.Close(); Main.Window.Close(); Folder.Dispose(); }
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
                Tell = (title, text) => said.Add(title + ": " + text), Ask = (_, _, _) => true
            };
            main.Open();
            main.GoToday();
            Wait();
            return new(folder, services, main, said, opened, copied);
        }

        /// <summary>Everything VoiceOver can reach, as "role: name", with its depth.</summary>
        private static IEnumerable<(string Role, string Name, NSObject Part)> Parts(NSObject from)
        {
            // Rows and tabs are parts of Apple's own making, which only answer to the accessibility questions.
            if (!from.RespondsToSelector(new Selector("accessibilityRole")) || !from.RespondsToSelector(new Selector("isAccessibilityElement"))) yield break;
            var part = Runtime.GetINativeObject<INSAccessibility>(from.Handle, false)!;
            string role = part.AccessibilityRole ?? "";
            string name = new[] { part.AccessibilityLabel, part.AccessibilityTitle, (part.AccessibilityTitleUIElement as NSTextField)?.StringValue, (part.AccessibilityValue as NSString)?.ToString() }.FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)) ?? "";
            if (part.AccessibilityElement) yield return (role, name, from);
            // The arrows of a scroll bar are Apple's own.
            if (role == "AXScrollBar") yield break;
            // Apple's lists only show their rows to others, which outside.applescript is for. Here the rows are asked themselves.
            if (from is NSTableView table)
            {
                for (nint row = 0; row < Math.Min(table.RowCount, 5); row++) if (table.GetView(0, row, true) is { } cell) foreach (var found in Parts(cell)) yield return found;
                yield break;
            }
            foreach (var child in part.AccessibilityChildren ?? [])
                foreach (var found in Parts(child)) yield return found;
        }

        private static void Named(NSWindow window, string title)
        {
            var parts = Parts(window.ContentView!).ToList();
            Console.WriteLine($"-- {title}, as VoiceOver finds it");
            foreach (var (role, name, _) in parts.Take(90)) Console.WriteLine($"   {role}: {name}");
            string[] need = ["AXButton", "AXCheckBox", "AXPopUpButton", "AXTable", "AXTextField", "AXTextArea", "AXRadioButton"];
            var bare = parts.Where(part => need.Contains(part.Role) && part.Name == "").Select(part => part.Role).ToList();
            True(parts.Count > 2, title + " has nothing to find");
            True(parts.All(part => part.Role != "AXPopUpButton" || part.Part is not INSAccessibility { AccessibilityLabel: null or "" }), title + " has a choice list that only says its value");
            True(bare.Count == 0, $"{title} has parts without a name: {string.Join(", ", bare)}");
        }

        // ---- Syncing ----

        /// <summary>Runs something later, also while a box is open.</summary>
        private static void After(double seconds, Action run) => NSRunLoop.Main.AddTimer(NSTimer.CreateTimer(seconds, _ => run()), NSRunLoopMode.Common);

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
            After(0.3, () => { number = ConnectBox.Last!.Text; typed = null; var typing = two.Services.Syncing.Wifi.Join(number.Replace(" ", ""), default); typing.ContinueWith(done => typed = done.Result, TaskScheduler.FromCurrentSynchronizationContext()); });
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
            void Look() { if (over) return; After(0.4, Look); if (ConnectBox.Last is { IsOpen: true } box) { shown.Add(box.Text); Named(box.Window, "Code"); box.OpenPage(); box.Window.PerformClose(null); } }
            After(0.4, Look);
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

        private static void EscapeIsTheCarefulAnswer()
        {
            foreach (var (text, code) in new[] { ("\u001b", (ushort)53), ("\r", (ushort)36) })
            {
                bool late = false, over = false;
                After(0.6, () => { if (NSApplication.SharedApplication.ModalWindow is { } box) NSApplication.SharedApplication.PostEvent(Key(box, text, code), false); });
                After(5, () => { if (over) return; late = true; NSApplication.SharedApplication.AbortModal(); });
                bool yes = SyncWindow.AskBetween("Make a new code?", "Make a new code", "Cancel");
                over = true;
                True(!late, $"Key {code} does not close it");
                True(!yes, $"Key {code} chose the other answer");
            }
        }

        private static void TheSyncWindowIsReadWell()
        {
            using var app = Open();
            string? opened = null;
            var window = new SyncWindow(app.Services.Syncing, page => { opened = page.Host; return true; }, [SyncWay.Google, SyncWay.Dropbox, SyncWay.Wifi]) { Speak = app.Said.Add };
            ConnectBox.Browser = (_, page) => { opened = page.Host; return true; };
            List<string> boxes = [];
            string trouble = "";
            void Step(int step)
            {
                try
                {
                    if (step < 2)
                    {
                        var box = ConnectBox.Last!;
                        boxes.Add(box.Window.Title);
                        Named(box.Window, box.Window.Title);
                        Picture(box.Window, "sync-connect-" + step);
                        if (step == 0) _ = box.Try(); else box.OpenPage();
                        Until(() => opened != null, "The browser was not opened");
                        boxes.Add(opened!);
                        opened = null;
                        After(0.8, () => Step(step + 1));
                        box.Window.PerformClose(null);
                        return;
                    }
                    True(window.Status == SyncPage.WifiNext, "The next step was not said: " + window.Status);
                    Named(window.Window, "Sync");
                    window.OpenPrivacy();
                    True(opened == AppInfo.Privacy.Host && window.Status == SyncPage.ReadPrivacy(_ => true), "The privacy policy was not opened: " + window.Status);
                    Picture(window.Window, "sync");
                }
                catch (Exception error) { trouble = error.Message; }
                if (step == 2 || trouble != "") Leave();
            }
            // A box can still be open in front of the window when something went wrong.
            bool over = false;
            void Leave() { if (over) return; NSApplication.SharedApplication.AbortModal(); After(0.5, Leave); }
            After(0.8, () => Step(0));
            try { window.Run(); } finally { over = true; ConnectBox.Browser = null; }
            Same("", trouble);
            Same("Connect Google, accounts.google.com, Connect Dropbox, www.dropbox.com", string.Join(", ", boxes));
            var typing = ConnectBox.TypeNumber(app.Services.Syncing, app.Said.Add);
            string said = "";
            After(0.3, () => { typing.Text = "12"; _ = typing.Try(); said = typing.Status; typing.Window.PerformClose(null); });
            True(!typing.Run(), "It says it is connected");
            Same("The number has 6 digits.", said);
        }

        private static void WhatComesInIsShown()
        {
            using var one = Open(library => library.SaveFinds([new(Sample.Pick(id: "x", title: "From One"), new(2026, 12, 1), "")]));
            using var two = Open();
            Command(two.Main.Window, "2");
            True(two.Main.Current == two.Main.Finds, "Not on Finds");
            Pair(one, two);
            Until(() => two.Main.Finds.Entries.Any(entry => entry.Text.Contains("From One", StringComparison.Ordinal)), "The list still shows the old finds");
            // While a box is open that saves what it showed, nothing comes in under it.
            one.Services.Library.SaveFinds([.. one.Services.Library.Finds, new(Sample.Pick(id: "y", title: "Later"), new(2026, 12, 2), "")]);
            bool early = false, over = false;
            // Without an event, a box can go on waiting after it was closed.
            void Leave() { if (over) return; NSApplication.SharedApplication.AbortModal(); After(0.5, Leave); }
            After(0.3, () => { _ = one.Services.Syncing.Now(false); Wait(1.5); early = two.Services.Library.Finds.Any(find => find.Pick.Title == "Later"); Leave(); });
            try { Ui.Show("A box", "It is open."); } finally { over = true; }
            True(!early, "It was changed under an open box");
            Until(() => two.Services.Library.Finds.Any(find => find.Pick.Title == "Later"), "It never came in after the box");
        }

        private static void SetupAsksAboutSyncing()
        {
            using var app = Open();
            using var setup = new SettingsWindow(app.Services, Choices.Default, true);
            setup.Tabs.SelectAt(7);
            Same("Sync", setup.Tabs.Selected.Label);
            Named(setup.Window, "Setup, Sync");
            Picture(setup.Window, "setup-sync");
            Same(0, setup.SyncResult.Count);
            Click(setup.Window.ContentView!, "My Dropbox");
            Click(setup.Window.ContentView!, "The same Wi-Fi, without an account");
            Same("Dropbox,Wifi", string.Join(",", setup.SyncResult));
            using var later = new SettingsWindow(app.Services, app.Services.Library.Choices, false);
            Same((nint)7, later.Tabs.Count);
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
            Same((nint)4, app.Main.Today.Table.RowCount);
            True(app.Main.Today.Entries[0].Text.Contains("Blue Song", StringComparison.Ordinal), app.Main.Today.Entries[0].Text);
            Same("Blue Song", app.Main.Today.Selected!.Pick!.Title);
            True(app.Main.Today.Details.Contains("dream pop", StringComparison.Ordinal), app.Main.Today.Details);
            True(app.Main.Window.FirstResponder == app.Main.Today.Table, "The list does not have the focus: " + app.Main.Window.FirstResponder);
            Press(app.Main.Window, "\uF701", 125);
            Same("Bill", app.Main.Today.Selected!.Pick!.Title);
            app.Main.Say("The status line is here.");
            Picture(app.Main.Window, "main");
        }

        private static void EverythingHasAName()
        {
            using var app = Open(library => library.SaveFinds([new(Sample.Pick(), new(2026, 12, 1), "note")]));
            Named(app.Main.Window, "Today");
            var words = Parts(app.Main.Today.Table).Select(part => part.Name).ToList();
            True(words.Any(text => text.Contains("Blue Song", StringComparison.Ordinal)), "The song is not in the list for VoiceOver: " + string.Join(" / ", words));
            Command(app.Main.Window, "2");
            Named(app.Main.Window, "Finds");
            Picture(app.Main.Window, "finds");
            Command(app.Main.Window, "3");
            Named(app.Main.Window, "History");
            using var settings = new SettingsWindow(app.Services, app.Services.Library.Choices, false);
            for (int page = 0; page < settings.Tabs.Count; page++)
            {
                settings.Tabs.SelectAt(page);
                Picture(settings.Window, "settings-" + (page + 1));
                Named(settings.Window, "Settings, " + settings.Tabs.Item(page).Label);
            }
            settings.Window.Close();
        }

        private static void KeysWork()
        {
            using var app = Open();
            var window = app.Main.Window;
            Command(window, "o");
            Same(1, app.Opened.Count);
            Same("Searching YouTube.", app.Main.Status);
            Command(window, "p");
            Same(2, app.Opened.Count);
            Command(window, "C", true);
            True(app.Copied.Single().Contains("Blue Song", StringComparison.Ordinal), app.Copied.Single());
            Command(window, "2");
            Same("Finds", app.Main.Current.Title);
            Command(window, "3");
            Same("History", app.Main.Current.Title);
            Command(window, "1");
            Same("Today", app.Main.Current.Title);
            Command(window, "4");
            True(app.Said[^1].StartsWith("Your music journey", StringComparison.Ordinal), app.Said[^1]);
            Command(window, "f");
            Same("Finds", app.Main.Current.Title);
            True(window.FirstResponder is NSTextView, "The search field does not have the focus");
            Command(window, "1");
            // Return looks for a preview. Nothing is online here, so it says so, and the second Return opens the full song.
            Press(window, "\r", 36);
            for (int wait = 0; wait < 100 && !app.Main.Status.StartsWith("No preview", StringComparison.Ordinal) && !app.Main.Status.StartsWith("The preview", StringComparison.Ordinal); wait++) Wait();
            Console.WriteLine("     Return said: " + app.Main.Status);
            True(app.Main.Status != "" && app.Main.Previews.Id == null, "Still looking: " + app.Main.Status);
        }

        private static void FindsCanBeSavedAndRemoved()
        {
            using var app = Open();
            app.Main.AskNote = (_, _) => "lovely";
            Command(app.Main.Window, "s");
            Same("Saved to Finds.", app.Said[^1]);
            Same("lovely", app.Services.Library.Finds.Single().Note);
            Command(app.Main.Window, "2");
            Same("Blue Song", app.Main.Finds.Selected!.Pick!.Title);
            Press(app.Main.Window, "\u007F", 51);
            Same(0, app.Services.Library.Finds.Count);
            Same("Removed.", app.Said[^1]);
            True(app.Main.Finds.Entries[0].Text.StartsWith("Nothing is saved yet", StringComparison.Ordinal), app.Main.Finds.Entries[0].Text);
        }

        private static void AChangedRowKeepsThePlace()
        {
            using var app = Open(library => library.SaveFinds([new(Sample.Pick(id: "1", title: "One"), new(2026, 12, 1), ""), new(Sample.Pick(id: "2", title: "Two"), new(2026, 12, 2), ""), new(Sample.Pick(id: "3", title: "Three"), new(2026, 12, 3), "")]));
            Command(app.Main.Window, "2");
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
            Command(app.Main.Window, "F", true);
            string message = app.Copied.Single();
            app.Main.Paste = () => message;
            Command(app.Main.Window, "V", true);
            var find = app.Services.Library.Finds.Single();
            Same("Shay", find.From);
            Same("Try this", find.Note);
            app.Main.Paste = () => "Hello";
            Command(app.Main.Window, "V", true);
            True(app.Said[^1].Contains("No find was found", StringComparison.Ordinal), app.Said[^1]);
        }

        private static void NeverAgainAsksHowFar()
        {
            using var app = Open();
            app.Main.AskBlock = pick =>
            {
                var form = new Dialogs.NeverForm(pick);
                Same(3, (int)form.What.ItemCount);
                True(!form.Collaborations.Enabled, "Collaborations are only for artists");
                form.Choose(BlockTarget.Artist);
                form.Collaborations.State = NSCellStateValue.On;
                return form.Chosen;
            };
            Command(app.Main.Window, "b");
            var block = app.Services.Library.Blocks.Single();
            Same(BlockTarget.Artist, block.Target);
            True(block.Wider, "The box was not kept");
            Same(4, app.Main.Today.Entries.Count);
        }

        private static void MenusForPicksAreFilled()
        {
            using var app = Open();
            using var shops = new NSMenu();
            app.Main.FillBuying(shops);
            True(shops.Items.Length > 5 && shops.Items.All(item => item.Title != ""), "Too few shops");
            using var platforms = new NSMenu();
            app.Main.FillPlatforms(platforms);
            True(platforms.Items.Length >= 2, "Too few platforms");
            True(shops.Items.Concat(platforms.Items).All(item => !item.Title.Contains("&&", StringComparison.Ordinal)), "Windows menu marks are left");
            app.Main.Donate();
            Same("https://www.paypal.com/paypalme/shaysters", app.Opened.Single());
            string help = MainWindow.KeyboardHelp;
            True(!help.Contains("Ctrl", StringComparison.Ordinal), "Windows keys in the help");
        }

        // ---- Settings ----

        private static void Click(NSObject window, string name)
        {
            var button = Parts(window).Select(part => part.Part is NSButtonCell cell ? cell.ControlView : part.Part).OfType<NSButton>().FirstOrDefault(button => button.Title == name) ?? throw new InvalidOperationException("No button called " + name);
            button.PerformClick(button);
            Wait(0.05);
        }

        private static void SettingsCanBeChanged()
        {
            using var app = Open();
            using var settings = new SettingsWindow(app.Services, app.Services.Library.Choices, false) { OfferLogin = () => true };
            settings.Window.OrderFront(null);
            Click(settings.Window.ContentView!, "An album");
            settings.Tabs.SelectAt(3);
            Click(settings.Window.ContentView!, "Before 1950");
            settings.Tabs.SelectAt(5);
            Click(settings.Window.ContentView!, "YouTube");
            settings.Tabs.SelectAt(6);
            Click(settings.Window.ContentView!, "Show a notification when the day's new picks come");
            var result = settings.Result;
            Same("Song,Artist", string.Join(",", result.Kinds));
            True(!result.Eras.Contains(0) && result.Eras.Contains(1950), "The era was not kept");
            Same("Spotify", result.DefaultPlatform);
            True(result.Notify && result.StartWithWindows, "The notification was not kept");
            True(result.AllGenres && result.AllCountries, "Every genre should still be ticked");
            Same(0, SettingsWindow.Wrapped(6, false, 7));
            Same(6, SettingsWindow.Wrapped(0, true, 7));
            settings.Window.Close();
        }

        private static void SettingsRefuseNothing()
        {
            using var app = Open();
            string? refused = null;
            using var settings = new SettingsWindow(app.Services, app.Services.Library.Choices, false) { Refuse = text => refused = text };
            settings.Tabs.SelectAt(1);
            settings.Window.OrderFront(null);
            Click(settings.Window.ContentView!, "Untick All Genres");
            settings.Tabs.SelectAt(4);
            settings.Accept();
            Same("Choose at least one genre.", refused);
            Same((nint)1, settings.Tabs.IndexOf(settings.Tabs.Selected));
            settings.Window.Close();
        }

        private static void LongListsCanBeSearchedAndTicked()
        {
            using var app = Open();
            using var settings = new SettingsWindow(app.Services, app.Services.Library.Choices with { AllGenres = false, GenreIds = [] }, false);
            settings.Tabs.SelectAt(1);
            settings.Window.OrderFront(null);
            var said = new List<string>();
            settings.Genres.Speak = said.Add;
            settings.Genres.Search("shoegaze");
            Same("shoegaze", settings.Genres.Shown[0].Item.Name.ToLowerInvariant());
            settings.Window.MakeFirstResponder(settings.Genres.Table);
            Press(settings.Window, " ", 49);
            True(said.Single().StartsWith("Ticked.", StringComparison.Ordinal), said.Single());
            True(settings.Result.GenreIds.Contains(settings.Genres.Shown[0].Item.Id), "The genre was not kept");
            Same((nint)0, settings.Genres.Table.SelectedRow);
            Press(settings.Window, " ", 49);
            Same(0, settings.Result.GenreIds.Count);
            settings.Window.Close();
        }

        private static void TheNeverAgainListCanBeEmptied()
        {
            using var folder = new TempFolder();
            var library = new Library(folder.Path);
            library.SaveBlocks([new(BlockTarget.Artist, "1", "One"), new(BlockTarget.Genre, "2", "Two")]);
            var list = new BlockedWindow(library);
            Same((nint)2, list.Table.RowCount);
            list.Remove();
            Same("Two", library.Blocks.Single().Name);
            list.Remove();
            Same(0, library.Blocks.Count);
            Same((nint)1, list.Table.RowCount);
        }

        private static void WhereToStartOpensAndCloses()
        {
            using var app = Open();
            Command(app.Main.Window, "t");
            var sheet = app.Main.Starting!;
            True(sheet != null, "It did not open");
            for (int wait = 0; wait < 100 && sheet!.Page.Entries[0].Text.StartsWith("Looking", StringComparison.Ordinal); wait++) Wait();
            Console.WriteLine("     It said: " + sheet!.Page.Entries[0].Text);
            Named(sheet.Window, "Where to start");
            Picture(sheet.Window, "where-to-start");
            sheet.Close();
            for (int wait = 0; wait < 30 && app.Main.Starting != null; wait++) Wait();
            True(app.Main.Starting == null, "It did not close");
            Command(app.Main.Window, "2");
            Same("Finds", app.Main.Current.Title);
        }

        private static void TabMovesOn()
        {
            using var app = Open();
            Press(app.Main.Window, "\t", 48);
            True(app.Main.Window.FirstResponder is ReadingView, "Tab went to " + app.Main.Window.FirstResponder);
            Press(app.Main.Window, "\t", 48);
            True(app.Main.Window.FirstResponder is not ReadingView, "Tab does not leave the details");
        }

        private static void NamesKeepTheirSigns()
        {
            using var app = Open();
            using var settings = new SettingsWindow(app.Services, app.Services.Library.Choices, false);
            settings.Tabs.SelectAt(1);
            settings.Window.MakeKeyAndOrderFront(null);
            settings.Genres.Search("r&b");
            Wait();
            string first = (settings.Genres.Table.GetView(0, 0, true) as NSButton)!.Title;
            True(first.Contains('&'), first);
            // Return in the search goes to the list. It must not press Save.
            settings.Window.MakeFirstResponder(settings.Genres.SearchField);
            Press(settings.Window, "\r", 36);
            True(settings.Window.FirstResponder == settings.Genres.Table, "Return went to " + settings.Window.FirstResponder);
            True(settings.Window.IsVisible, "Return closed the settings");
            settings.Window.Close();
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
            var player = AVFoundation.AVAudioPlayer.FromData(NSData.FromArray(sound.ToArray()), out var error);
            True(player != null && error == null, "The sound could not be read: " + error);
            Console.WriteLine("     Playing works here: " + player!.Play());
            player.Stop();
        }

        private static void ClosingIsAChoice()
        {
            using var app = Open();
            int quits = 0, asked = 0;
            (OnClose, bool)? answer = null;
            app.Main.Quit = () => quits++;
            app.Main.AskClosing = () => { asked++; return answer; };
            var library = app.Services.Library;
            library.SaveChoices(library.Choices with { Notify = true });
            app.Main.Window.PerformClose(null);
            Wait();
            True(app.Main.Window.IsVisible && asked == 1 && quits == 0, "Cancel closed the window");
            answer = (OnClose.KeepRunning, true);
            app.Main.Window.PerformClose(null);
            Wait();
            True(!app.Main.Window.IsVisible && quits == 0, "It did not keep running");
            app.Main.Open();
            Wait();
            app.Main.Window.PerformClose(null);
            Wait();
            True(asked == 2 && quits == 0, "It asked again");
            library.SaveChoices(library.Choices with { Notify = false });
            app.Main.Open();
            Wait();
            app.Main.Window.PerformClose(null);
            Wait();
            True(asked == 2 && quits == 1, "Without the notification it did not quit");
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
    }
}
