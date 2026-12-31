using System.Net;

namespace DailyFinds;

/// <summary>Nothing goes online in these tests.</summary>
internal sealed class NoWeb : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken c) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
}

internal sealed class Clock : TimeProvider
{
    internal TimeSpan Ahead;
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
}

[Register("TestDelegate")]
public sealed class TestDelegate : UIApplicationDelegate
{
    [Export("window")]
    public new UIWindow? Window { get; set; }

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        // The app does this as well. Without it, asking for time in the background ends the tests.
        BackgroundTasks.BGTaskScheduler.Shared.Register("io.github.shaysters.dailyfinds.next", null, task => task.SetTaskCompleted(true));
        Window = new UIWindow(UIScreen.MainScreen.Bounds) { RootViewController = new UIViewController() };
        Window.MakeKeyAndVisible();
        _ = Run();
        return true;
    }

    private async Task Run()
    {
        await Task.Delay(500);
        Environment.Exit(await new IosTests(Window!).All());
    }
}

internal sealed class IosTests(UIWindow window)
{
    private Services app = null!;
    private Tabs tabs = null!;
    private Clock clock = null!;
    private readonly List<string> said = [], opened = [];
    private string? copied;

    internal async Task<int> All()
    {
        if (Environment.GetEnvironmentVariable("SEED") is { } seed) { Seed(seed); Console.WriteLine("Seeded."); return 0; }
        int failed = 0;
        foreach (var (name, test) in new (string, Func<Task>)[]
        {
            (nameof(TodayIsListed), TodayIsListed), (nameof(ActionsAreOnTheLine), ActionsAreOnTheLine), (nameof(EverythingHasAName), EverythingHasAName),
            (nameof(ALineIsRewrittenWhereItIs), ALineIsRewrittenWhereItIs), (nameof(AFindIsKeptAndRemoved), AFindIsKeptAndRemoved), (nameof(ASoundPlaysAndStops), ASoundPlaysAndStops),
            (nameof(SettingsAreSavedWhenLeft), SettingsAreSavedWhenLeft), (nameof(NothingChosenIsNotSaved), NothingChosenIsNotSaved), (nameof(GenresCanBeSearchedAndTicked), GenresCanBeSearchedAndTicked),
            (nameof(ANewDayIsOffered), ANewDayIsOffered), (nameof(TheNeverAgainListIsShown), TheNeverAgainListIsShown), (nameof(SetupKeepsWhatIsChosenFirst), SetupKeepsWhatIsChosenFirst),
            (nameof(AMissingPickFillsInWhereItIs), AMissingPickFillsInWhereItIs), (nameof(WhatWasWrittenIsNotLost), WhatWasWrittenIsNotLost), (nameof(EveryLineOfALongListIsRight), EveryLineOfALongListIsRight), (nameof(LeavingTicksThroughTheTabIsTold), LeavingTicksThroughTheTabIsTold),
            (nameof(TheSyncPageConnectsTwoCopies), TheSyncPageConnectsTwoCopies), (nameof(ASyncCodeIsMadeShownAndChanged), ASyncCodeIsMadeShownAndChanged), (nameof(WhatComesInIsShown), WhatComesInIsShown), (nameof(SetupConnectsWhatWasTicked), SetupConnectsWhatWasTicked),
            (nameof(KeysAreNotInTheBackup), KeysAreNotInTheBackup)
        })
        {
            using var folder = new TempFolder();
            try { await Open(folder); await test(); Console.WriteLine($"ok   {name}"); }
            catch (Exception error) { failed++; Console.WriteLine($"FAIL {name}: {error}"); }
            tabs.Went();
        }
        Console.WriteLine(failed == 0 ? "All iPhone tests passed." : $"{failed} iPhone tests failed.");
        return failed == 0 ? 0 : 1;
    }

    // ---- Helpers ----

    private static void True(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
    private static void Same<T>(T expected, T found) => True(EqualityComparer<T>.Default.Equals(expected, found), $"Expected: {expected}\nFound: {found}");
    private static Task Wait(int time = 700) => Task.Delay(time);

    private static void Fill(Library library, DateOnly today)
    {
        library.SaveChoices(Choices.Default with { Platforms = ["YouTube", "Spotify"], CheckUpdates = false });
        library.AddDay(Sample.Day(today.AddDays(-1).ToString("yyyy-MM-dd"), Sample.Pick(PickKind.Song, "old", "Older Song", "Dora")));
        library.AddDay(Sample.Day(today.ToString("yyyy-MM-dd"), Sample.Pick(PickKind.Song, "s", "Blue Song", "Anna"), Sample.Pick(PickKind.Artist, "a", "Bill", "Bill"), Sample.Pick(PickKind.Album, "l", "Long Album", "Carla")));
    }

    /// <summary>Files for the tests that use the real app from outside.</summary>
    private static void Seed(string folder)
    {
        var library = new Library(folder);
        var today = DateOnly.FromDateTime(DateTime.Now);
        Fill(library, today);
        library.FillDay(today, [], null, onThisDayDone: true, onThisDayOff: true);
        library.SaveSeenVersion(new(99, 0, 0));
    }

    private async Task Open(TempFolder folder)
    {
        clock = new();
        app = new(folder.Path, new NoWeb(), clock, WifiPlaces.Here)
        {
            Speak = said.Add, Copied = () => copied, OpenAddress = address => { opened.Add(address.AbsoluteUri); return Task.FromResult(true); }
        };
        Fill(app.Library, app.Days.Today);
        said.Clear(); opened.Clear(); copied = null;
        window.RootViewController = tabs = new Tabs(app);
        await Wait();
    }

    private Screen Now => tabs.Current!;
    private static IEnumerable<Row> Lines(Screen screen) => screen.Parts.SelectMany(part => part.Rows);
    private static Row Line(Screen screen, string start) => Lines(screen).FirstOrDefault(row => row.Text.StartsWith(start, StringComparison.Ordinal))
        ?? throw new InvalidOperationException($"No line starts with {start}: {string.Join(" | ", Lines(screen).Select(row => row.Text))}");
    private async Task Press(string start) { Line(Now, start).Run!(); await Wait(); }
    private async Task Back() { Now.NavigationController!.PopViewController(false); await Wait(); }
    private async Task Tab(int at) { tabs.SelectedIndex = at; await Wait(); }

    private static RowCell Cell(Screen screen, string start)
    {
        screen.List.LayoutIfNeeded();
        return screen.List.VisibleCells.OfType<RowCell>().FirstOrDefault(cell => cell.AccessibilityLabel?.StartsWith(start, StringComparison.Ordinal) == true) ?? throw new InvalidOperationException("Not on screen: " + start);
    }

    /// <summary>What came up in front of the app.</summary>
    private UIViewController? Front => tabs.PresentedViewController;
    private T Top<T>() where T : UIViewController => (Front as UINavigationController)?.TopViewController as T ?? throw new InvalidOperationException($"{typeof(T).Name} did not come up, but {Front}");

    // ---- Tests ----

    private Task TodayIsListed()
    {
        Same("Song: Blue Song by Anna, 1991, dream pop", Line(Now, "Song").Text);
        string[] kinds = [.. Now.Parts[1].Rows.Select(row => row.Text.Split(':')[0])];
        Same("Song,Artist,Album,On this day", string.Join(",", kinds));
        Same(app.Days.Today.ToString("D"), Now.Parts[1].Title);
        var empty = Cell(Now, "On this day");
        True(empty.AccessibilityTraits.HasFlag(UIAccessibilityTrait.StaticText), "An empty line sounds like a button");
        return Task.CompletedTask;
    }

    private async Task ActionsAreOnTheLine()
    {
        var cell = Cell(Now, "Song");
        True(cell.IsAccessibilityElement, "The line is not one stop");
        // Asked the way VoiceOver asks.
        var actions = ObjCRuntime.Runtime.GetNSObject<NSArray>(Ask(cell.Handle, ObjCRuntime.Selector.GetHandle("accessibilityCustomActions")))!;
        var names = Enumerable.Range(0, (int)actions.Count).Select(at => actions.GetItem<UIAccessibilityCustomAction>((nuint)at)!.Name).ToArray();
        Console.WriteLine("   " + string.Join(" | ", names));
        Same("Play preview", names[0]);
        foreach (string name in new[] { "Search YouTube", "Open somewhere else", "Support the artist", "Save to Finds", "Where to start with this artist", "Share", "Send to a friend", "Never again" }) True(names.Contains(name), name + " is missing");
        // Done the way VoiceOver does it: the action names who to ask, and what.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        nint search = actions.GetItem<UIAccessibilityCustomAction>((nuint)Array.IndexOf(names, "Search YouTube"))!.Handle;
        nint who = Ask(search, ObjCRuntime.Selector.GetHandle("target")), what = Ask(search, ObjCRuntime.Selector.GetHandle("selector"));
        True(who != 0 && what != 0, "The action does nothing");
        True(Do(who, what, search) != 0, "The action says it did not work");
        await Wait();
        True(opened.Single().StartsWith("https://www.youtube.com/results?search_query=Anna", StringComparison.Ordinal), opened[0]);
        Same("Searching YouTube.", Now.Line);
    }

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint Ask(nint who, nint what);

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern byte Do(nint who, nint what, nint with);

    private async Task EverythingHasAName()
    {
        async Task Look(string where)
        {
            Now.List.LayoutIfNeeded();
            Console.WriteLine($"-- {where}, as VoiceOver finds it");
            foreach (var cell in Now.List.VisibleCells.OfType<RowCell>())
            {
                Console.WriteLine($"   {cell.AccessibilityLabel}{(cell.Said is { } value ? ", " + value : "")}, {cell.AccessibilityTraits}");
                True(!string.IsNullOrWhiteSpace(cell.AccessibilityLabel), where + " has a line without words");
            }
            var keys = Now.Parts.Select(part => part.Rows.Select(row => row.Key).ToArray());
            True(keys.All(part => part.Distinct().Count() == part.Length), where + " has two lines with the same key");
            await Wait(50);
        }
        for (int tab = 0; tab < 4; tab++) { await Tab(tab); await Look(Now.Title!); }
        foreach (string page in new[] { "Picks", "Genres", "Countries", "Eras", "Music", "Platforms", "App", "Never again", "How it works", "What's new", "About" }) { await Press(page); await Look(page); await Back(); }
        await Tab(0);
        await Press("Album");
        await Look("A pick");
    }

    private async Task ALineIsRewrittenWhereItIs()
    {
        await Press("Song");
        var cell = Cell(Now, "Save to Finds");
        app.Library.Keep(Sample.Pick(PickKind.Song, "s", "Blue Song", "Anna"), app.Days.Today, "");
        Now.Refresh();
        await Wait();
        Same("Edit note", cell.AccessibilityLabel);
        await Back();
        await Tab(1);
        var find = Cell(Now, "Song");
        Same("1 find", Now.Parts[1].Title);
        app.Library.Keep(Sample.Pick(PickKind.Album, "l", "Long Album", "Carla"), app.Days.Today, "");
        Now.Refresh();
        await Wait();
        Same("2 finds", Now.Parts[1].Title);
        True(ReferenceEquals(find, Cell(Now, "Song")), "The line VoiceOver was on was made again");
        ((SearchScreen)Now).Look("carla");
        await Wait();
        Same("1 find", Now.Parts[1].Title);
    }

    private async Task AFindIsKeptAndRemoved()
    {
        await Press("Song");
        await Press("Save to Finds");
        var note = Top<WriteScreen>();
        Same("Note, optional", note.Boxes[0].AccessibilityLabel);
        note.Boxes[0].Text = " Lovely ";
        note.Finish();
        await Wait(1200);
        Same("Lovely", app.Library.Finds.Single().Note);
        Same("Saved to Finds.", said.Last());
        Line(Now, "Edit note");
        await Tab(1);
        await Press("Song: Blue Song");
        Line(Now, "Note: Lovely");
        Line(Now, "Remove from Finds");
        // The question before removing is tried from outside.
        app.Library.SaveFinds([]);
        Now.Write(PickMenu.Removed);
        Now.Reload();
        await Wait(1000);
        Same("Finds", Now.Title);
        Same("Removed.", Now.Line);
        Line(Now, "Nothing is saved yet");
        copied = "nothing useful";
        await Press("Add from a friend");
        True(Front is UIAlertController { Title: "Add a find from a friend" }, "No answer to a wrong message");
        await tabs.DismissViewControllerAsync(false);
        copied = FindMessage.Write(Sample.Pick(PickKind.Song, "f", "Friend Song", "Fay"), "Listen!", "Sam", Platforms.For("YouTube", Sample.Pick(PickKind.Song, "f", "Friend Song", "Fay")));
        await Press("Add from a friend");
        True(Front is UIAlertController { Title: "Add this to your finds?" } box && box.Message!.Contains("Friend Song by Fay") && box.Message.Contains("From Sam, who says: Listen!"), "The friend's find was not asked about");
        await tabs.DismissViewControllerAsync(false);
    }

    private static byte[] Tone()
    {
        const int rate = 8000, samples = rate * 3;
        using var stream = new MemoryStream();
        using var file = new BinaryWriter(stream);
        file.Write("RIFF"u8); file.Write(36 + samples * 2); file.Write("WAVEfmt "u8); file.Write(16); file.Write((short)1); file.Write((short)1); file.Write(rate); file.Write(rate * 2); file.Write((short)2); file.Write((short)16);
        file.Write("data"u8); file.Write(samples * 2);
        for (int at = 0; at < samples; at++) file.Write((short)(Math.Sin(at * 0.3) * 3000));
        file.Flush();
        return stream.ToArray();
    }

    private async Task ASoundPlaysAndStops()
    {
        app.Previews.Volume = 0;
        var free = Sample.Pick(PickKind.Song, "free", "Free Song", "Gus") with { Free = new("a", "b.mp3", "Free Song", "https://creativecommons.org/licenses/by/4.0/") };
        app.Previews.Get = (_, _) => Task.FromResult(Tone());
        var entry = new PickEntry(app.Lists.Row(free), app.Days.Today, free);
        await PickMenu.Preview(Now, entry, Place.Today);
        await Wait();
        Same("Loading the song...", said.Last());
        Same("Playing Free Song, the whole song", Now.Line);
        True(!Now.StopButton.Hidden, "There is no stop button");
        True(UIApplication.SharedApplication.IdleTimerDisabled, "The screen would go off");
        True(Now.AccessibilityPerformMagicTap(), "Magic tap did nothing");
        await Wait();
        True(app.Previews.Id == null && Now.StopButton.Hidden && Now.Line == "" && !UIApplication.SharedApplication.IdleTimerDisabled, "It did not stop");
        await PickMenu.Preview(Now, entry, Place.Today);
        await Wait(4200);
        True(app.Previews.Id == null, "It did not end by itself");
        app.Previews.Get = (_, _) => Task.FromResult(new byte[] { 1, 2, 3 });
        await PickMenu.Preview(Now, entry, Place.Today);
        Same("The preview could not be reached. Try again in a moment.", said.Last());
        // The other picks have none, and nothing goes online here.
        await PickMenu.Preview(Now, Now.Parts[1].Rows.Count > 0 ? app.Lists.Today(app.Library.Day(app.Days.Today), app.Days.Today)[0] : entry, Place.Today);
        await Wait();
        Console.WriteLine($"   without a preview: {Front?.Title ?? said.Last()}");
        if (Front != null) await tabs.DismissViewControllerAsync(false);
    }

    private async Task SettingsAreSavedWhenLeft()
    {
        await Tab(3);
        await Press("Picks");
        await Press("At a time I choose");
        Line(Now, "Time: ");
        await Press("An artist");
        await Press("Saturday");
        True(Cell(Now, "An artist").Said == "Off", "The switch still says on");
        await Press("Time: ");
        True(Top<TimeScreen>().Picker.Date != null, "There is no time");
        await tabs.DismissViewControllerAsync(false);
        Same(3, app.Choices.Kinds.Count);
        await Back();
        Same(2, app.Choices.Kinds.Count);
        Same(new TimeOnly(9, 0), app.Choices.NewDayAt);
        True(app.Choices.SurpriseOn.SetEquals([DayOfWeek.Saturday]), "The surprise day was not kept");
        await Press("Music");
        await Press("Hidden gems");
        True(Cell(Now, "Hidden gems").AccessibilityTraits.HasFlag(UIAccessibilityTrait.Selected) && !Cell(Now, "Balanced").AccessibilityTraits.HasFlag(UIAccessibilityTrait.Selected), "The wrong choice is selected");
        // Leaving the app also saves.
        app.Leaving();
        Same(Popularity.HiddenGems, app.Choices.Popularity);
        Same(2, app.Choices.Kinds.Count);
        await Back();
        Line(Now, "Music: hidden gems, any songs");
    }

    private async Task NothingChosenIsNotSaved()
    {
        await Tab(3);
        await Press("Platforms");
        await Press("Spotify");
        await Press("YouTube");
        await Back();
        await Wait();
        True(Front is UIAlertController { Title: "This was not changed" } box && box.Message!.StartsWith("Choose at least one platform."), $"Nothing was said: {Front}");
        Same(2, app.Choices.Platforms.Count);
        await tabs.DismissViewControllerAsync(false);
        await Press("Genres");
        await Press("Tick none");
        string family = Now.Parts[1].Rows[0].Key;
        await Press(family);
        await Back();
        True(Front == null, "It complains too early");
        await Press(family);
        Now.Parts[1].Rows[0].Run!();
        await Back();
        await Back();
        True(Front == null && !app.Choices.AllGenres && app.Choices.GenreIds.Count > 0, "One genre was not kept");
    }

    private async Task GenresCanBeSearchedAndTicked()
    {
        await Tab(3);
        await Press("Genres");
        Same($"All {app.Genres.All.Count} ticked", Now.Parts[1].Title);
        await Press("Tick none");
        Same("None ticked.", said.Last());
        ((SearchScreen)Now).Look("shoegaze");
        await Wait();
        Same("shoegaze, under alternative rock", Now.Parts[1].Rows[0].Text.ToLowerInvariant());
        await Press(Now.Parts[1].Rows[0].Text);
        Same("Ticked", Cell(Now, Now.Parts[1].Rows[0].Text).Said);
        ((SearchScreen)Now).Look("");
        await Wait();
        True(!Now.Parts[1].Title.StartsWith("None"), "The search lost the tick");
        await Back();
        True(!app.Choices.AllGenres && app.Choices.GenreIds.Count >= 1, "The genre was not kept");
        await Press("Countries");
        await Press("Choose countries");
        ((SearchScreen)Now).Look("scotland");
        await Wait();
        Line(Now, "Scotland, under United Kingdom");
    }

    private async Task ANewDayIsOffered()
    {
        var before = app.Days.Today;
        app.Library.AddDay(Sample.Day(before.AddDays(1).ToString("yyyy-MM-dd"), Sample.Pick(PickKind.Song, "n", "New Song", "Nora"), Sample.Pick(PickKind.Artist, "m", "Mo", "Mo"), Sample.Pick(PickKind.Album, "k", "Kite", "Kim")));
        clock.Ahead = TimeSpan.FromDays(1);
        await Tab(1);
        tabs.Went();
        tabs.Came();
        await Wait();
        Same("New picks are ready on the Today tab.", said.First(text => text.StartsWith("New")));
        await Tab(0);
        Line(Now, "Song: Blue Song");
        await Press("Show the new picks");
        Line(Now, "Song: New Song");
        Same(0, Now.Parts[0].Rows.Count);
        await Tab(2);
        Line(Now, before.ToString("D") + ", Song: Blue Song");
    }

    private async Task TheNeverAgainListIsShown()
    {
        app.Library.Never(new(BlockTarget.Artist, "x", "Loud Band"));
        app.Library.Never(new(BlockTarget.Song, "y", "Sad Song by Sue"));
        await Tab(3);
        await Press("Never again list: 2");
        await Press("Artist: Loud Band");
        var wider = Top<SwitchScreen>();
        await Wait();
        Line(wider, "Also when they are a guest").Run!();
        True(wider.Parts[0].Rows[0].On, "The switch did not change");
        Line(wider, "Remove from this list").Run!();
        await Wait(1200);
        Same(1, app.Library.Blocks.Count);
        Same("Removed.", said.Last());
        Line(Now, "Song: Sad Song");
        await Tab(0);
        await Press("Song");
        await Press("Never again");
        Line(Top<ChooseScreen>(), "Just this song: Blue Song by Anna").Run!();
        await Wait(1200);
        Same(2, app.Library.Blocks.Count);
        True(said.Last().StartsWith("Never again, from your next new picks"), said.Last());
    }

    private async Task AMissingPickFillsInWhereItIs()
    {
        var date = app.Days.Today.AddDays(1);
        clock.Ahead = TimeSpan.FromDays(1);
        app.Library.AddDay(Sample.Day(date.ToString("yyyy-MM-dd"), Sample.Pick(PickKind.Song, "n", "New Song", "Nora"), Sample.Pick(PickKind.Artist, "m", "Mo", "Mo")));
        ((TodayScreen)Now).ShowNew();
        await Wait();
        var waiting = Cell(Now, "Album: still looking");
        app.Library.FillDay(date, [Sample.Pick(PickKind.Album, "k", "Kite", "Kim")], null);
        Now.Refresh();
        await Wait();
        Same("Album: Kite by Kim, 1991, dream pop", waiting.AccessibilityLabel);
        True(waiting.AccessibilityTraits.HasFlag(UIAccessibilityTrait.Button), "It still sounds empty");
    }

    private async Task WhatWasWrittenIsNotLost()
    {
        await Press("Song");
        await Press("Save to Finds");
        var note = Top<WriteScreen>();
        True(!note.ModalInPresentation, "An empty note cannot be swiped away");
        note.Boxes[0].BecomeFirstResponder();
        note.Boxes[0].InsertText("Something long");
        await Wait();
        True(note.ModalInPresentation, "A swipe would lose the note");
        note.AccessibilityPerformEscape();
        await Wait();
        True(Front!.PresentedViewController is UIAlertController { Title: "Leave without saving?" }, "The scrub lost the note without asking");
        await tabs.DismissViewControllerAsync(false);
    }

    private async Task EveryLineOfALongListIsRight()
    {
        await Tab(3);
        await Press("Genres");
        await Press(app.Genres.Families[0]);
        await Press("Tick none");
        int all = Now.Parts[1].Rows.Count;
        for (int at = 0; at < Math.Min(all, 60); at += 3)
        {
            Now.List.ScrollToRow(NSIndexPath.FromRowSection(at, 1), UITableViewScrollPosition.Top, false);
            await Wait(60);
            foreach (var cell in Now.List.VisibleCells.OfType<RowCell>().Where(cell => cell.Said != null)) Same("Not ticked", cell.Said);
        }
        await Press("Tick all");
        for (int at = Math.Min(all, 60) - 1; at >= 0; at -= 3)
        {
            Now.List.ScrollToRow(NSIndexPath.FromRowSection(at, 1), UITableViewScrollPosition.Top, false);
            await Wait(60);
            foreach (var cell in Now.List.VisibleCells.OfType<RowCell>().Where(cell => cell.Said != null)) Same("Ticked", cell.Said);
        }
    }

    private async Task LeavingTicksThroughTheTabIsTold()
    {
        await Tab(3);
        await Press("Genres");
        await Press("Tick none");
        await Press(app.Genres.Families[0]);
        // What a second tap on the tab does.
        Now.NavigationController!.PopToRootViewController(true);
        await Wait(1200);
        True(Front is UIAlertController { Title: "This was not changed" }, $"Nothing was said: {Front}");
        True(app.Choices.AllGenres, "Nothing chosen was saved");
        await tabs.DismissViewControllerAsync(false);
    }

    private async Task SetupKeepsWhatIsChosenFirst()
    {
        using var folder = new TempFolder();
        app = new(folder.Path, new NoWeb(), null, WifiPlaces.Here) { Speak = said.Add };
        bool begun = false;
        app.Begun = _ => begun = true;
        var way = new UINavigationController(new SetupScreen(app));
        window.RootViewController = way;
        await Wait();
        var setup = (Screen)way.TopViewController!;
        Line(setup, "Eras").Run!();
        await Wait();
        Line((Screen)way.TopViewController!, "Before 1950").Run!();
        way.PopViewController(false);
        await Wait();
        True(!app.Library.HasChoices, "Setup was over too early");
        Line(setup, "Eras: 8 of 9");
        // Not the text that begins with the same word.
        Lines(setup).Single(row => row.Text == "Start").Run!();
        True(begun && app.Library.HasChoices && !app.Library.Choices.Eras.Contains(0), "The choice from setup was lost");
    }

    // ---- Syncing ----

    private static async Task Until(Func<bool> done, string why)
    {
        for (int turn = 0; turn < 200 && !done(); turn++) await Task.Delay(50);
        True(done(), why);
    }

    /// <summary>A second copy of the app, without pages. It never leaves this pretend phone.</summary>
    private static Services Other(TempFolder folder)
    {
        Services other = new(folder.Path, new NoWeb(), null, WifiPlaces.Here);
        Fill(other.Library, other.Days.Today);
        other.Library.SaveFinds([new(Sample.Pick(PickKind.Song, "x", "From Two", "Tom"), other.Days.Today, "")]);
        return other;
    }

    private static IEnumerable<UIView> Inside(UIView view) => view.Subviews.SelectMany(Inside).Prepend(view);

    /// <summary>Everything that can be used or read has a name.</summary>
    private static void Named(ConnectScreen page)
    {
        foreach (var view in Inside(page.View!))
        {
            if (view is UIButton button) True(button.CurrentTitle is { Length: > 0 }, page.Title + ": a button without a name");
            if (view is UITextField field) True(field.AccessibilityLabel is { Length: > 0 }, page.Title + ": a box without a name");
        }
    }

    private async Task TheSyncPageConnectsTwoCopies()
    {
        using var folder = new TempFolder();
        var two = Other(folder);
        _ = app.Syncing.Wake();
        _ = two.Syncing.Wake();
        await Tab(3);
        await Press("Sync with other devices: off");
        await Press("Privacy policy");
        Same(AppInfo.Privacy.AbsoluteUri, opened[^1]);
        Line(Now, SyncPage.NoDevice);
        True(Line(Now, "Sync now").Run == null, "It can sync with nothing");
        // A number that is not right first, then the right one, typed on the real page.
        await Press("Type a number from another device...");
        var typing = Top<ConnectScreen>();
        Named(typing);
        typing.Text = "12";
        await typing.Try();
        Same("The number has 6 digits.", typing.Status);
        Same("The number has 6 digits.", said.Last());
        string number = SyncLink.NewNumber();
        var showing = two.Syncing.Wifi.Show(number, default);
        typing.Text = number;
        await typing.Try();
        await Until(() => showing.IsCompleted && Front == null, "It did not connect: " + typing.Status);
        await Wait();
        True(said.Last().StartsWith("Connected with "), said.Last());
        True(Lines(Now).Any(row => row.Text.Contains(", synced at ")), "The device is not listed");
        await Until(() => app.Library.Finds.Any(find => find.Pick.Title == "From Two"), "The find did not come over");
        // The other way round, with a third one.
        using var place = new TempFolder();
        var three = Other(place);
        _ = three.Syncing.Wake();
        await Press("Show a number here...");
        var shown = Top<ConnectScreen>();
        Named(shown);
        Same(11, shown.Text.Length);
        True(said.Last().Contains(shown.Text), "The number was not said: " + said.Last());
        await three.Syncing.Wifi.Join(shown.Text.Replace(" ", ""), default);
        await Until(() => Front == null, "It did not close by itself");
        await Wait();
        Same(2, Lines(Now).Count(row => row.Text.StartsWith("Disconnect ")));
        await Press("Disconnect ");
        True(Front is UIAlertController { Title: "Sync with other devices" }, "It does not ask first");
        await tabs.DismissViewControllerAsync(false);
        two.Syncing.Dispose();
        three.Syncing.Dispose();
    }

    private async Task ASyncCodeIsMadeShownAndChanged()
    {
        using TempFolder folder = new(), other = new();
        Environment.SetEnvironmentVariable("DAILYFINDS_SERVICE", "http://127.0.0.1:1/");
        var shelf = new PretendShelf();
        app = new(folder.Path, shelf.Door(), clock, WifiPlaces.Here) { Speak = said.Add };
        Services two = new(other.Path, shelf.Door(), null, WifiPlaces.Here);
        Environment.SetEnvironmentVariable("DAILYFINDS_SERVICE", null);
        Fill(app.Library, app.Days.Today);
        Fill(two.Library, two.Days.Today);
        app.Library.SaveFinds([new(Sample.Pick(PickKind.Song, "x", "From One", "Tom"), app.Days.Today, "")]);
        window.RootViewController = tabs = new Tabs(app);
        string copied = "";
        var before = SyncScreen.ToClipboard;
        SyncScreen.ToClipboard = text => copied = text;
        try
        {
            await Wait();
            await Tab(3);
            await Press("Sync with other devices: off");
            await Press("Make a code...");
            await Until(() => Front is UINavigationController { TopViewController: ConnectScreen }, "The code was not shown");
            var shown = Top<ConnectScreen>();
            Named(shown);
            string first = shown.Text;
            shown.Page!.Value.Run();
            Same(SyncPage.CodeCopied, shown.Status);
            True(System.Text.RegularExpressions.Regex.IsMatch(copied, @"^\d{5}( \d{5}){5}$"), "Copied: " + copied);
            shown.Close(false);
            await Until(() => Front == null, "It does not close");
            await two.Syncing.TypeCode(first, default);
            True(two.Library.Finds.Any(find => find.Pick.Title == "From One"), "The find did not come over");
            await Wait();
            await Press("Type a code from another device...");
            var typing = Top<ConnectScreen>();
            Named(typing);
            typing.Text = "12";
            await typing.Try();
            True(typing.Status.Contains("30 digits"), typing.Status);
            typing.Close(false);
            await Until(() => Front == null, "It does not close");
            await Wait();
            await Press("Disconnect sync code...");
            True(Front is UIAlertController, "It does not ask first");
            await tabs.DismissViewControllerAsync(false);
        }
        finally { SyncScreen.ToClipboard = before; two.Syncing.Dispose(); }
    }

    private async Task WhatComesInIsShown()
    {
        using var folder = new TempFolder();
        var two = Other(folder);
        _ = app.Syncing.Wake();
        _ = two.Syncing.Wake();
        await Tab(1);
        string number = SyncLink.NewNumber();
        var showing = two.Syncing.Wifi.Show(number, default);
        await app.Syncing.Wifi.Join(number, default);
        await showing;
        await Until(() => Lines(Now).Any(row => row.Text.Contains("From Two")), "The list still shows the old finds");
        // While a page is open that saves what it showed, nothing comes in under it.
        await Tab(3);
        await Press("Eras");
        Same(1, app.Editing);
        two.Library.SaveFinds([.. two.Library.Finds, new(Sample.Pick(PickKind.Song, "y", "Later", "Lea"), two.Days.Today, "")]);
        _ = two.Syncing.Now(false);
        await Wait(1500);
        True(app.Library.Finds.All(find => find.Pick.Title != "Later"), "It was changed under an open page");
        await Back();
        Same(0, app.Editing);
        await Until(() => app.Library.Finds.Any(find => find.Pick.Title == "Later"), "It never came in after the page");
        // Once the app is left, nothing has to wait for the page, and the page takes over what came in.
        await Press("Eras");
        int less = Choices.EveryEra[0];
        two.Library.SaveChoices(two.Library.Choices with { Eras = two.Library.Choices.Eras.Remove(less) });
        app.Behind = true;
        _ = two.Syncing.Now(false);
        await Until(() => !app.Choices.Eras.Contains(less), "It waited for a page that nobody sees");
        app.Behind = false;
        await Back();
        True(!app.Choices.Eras.Contains(less), "The page saved its old choices over what came in");
        two.Syncing.Dispose();
    }

    private async Task SetupConnectsWhatWasTicked()
    {
        using var folder = new TempFolder();
        app = new(folder.Path, new NoWeb(), null, WifiPlaces.Here) { Speak = said.Add, OpenAddress = address => { opened.Add(address.Host); return Task.FromResult(true); } };
        app.Begun = connect => window.RootViewController = tabs = new Tabs(app) { Connect = connect };
        var way = new UINavigationController(new SetupScreen(app));
        window.RootViewController = way;
        await Wait();
        var setup = (Screen)way.TopViewController!;
        True(Lines(setup).Any(row => row.Text.Contains("Google")), "Google is not offered");
        Line(setup, "My Dropbox").Run!();
        Line(setup, "The same Wi-Fi").Run!();
        Lines(setup).Single(row => row.Text == "Start").Run!();
        await Wait(2500);
        True(app.Connecting, "Picks are looked for before the devices are connected");
        Same(2, app.Syncing.Planned.Count);
        var page = (Front as UINavigationController)?.TopViewController as SyncScreen;
        True(page != null, $"The page for syncing did not come up, but {Front}");
        var box = (Front!.PresentedViewController as UINavigationController)?.TopViewController as ConnectScreen;
        True(box != null, "Dropbox was not asked for");
        Same("Connect Dropbox", box!.Title);
        Named(box);
        box.Page!.Value.Run();
        await Wait();
        Same("www.dropbox.com", opened.LastOrDefault());
        box.Close(false);
        await Wait(1200);
        True(page!.Line.EndsWith(SyncPage.WifiNext), "The next step was not said: " + page.Line);
        page.Leave();
        await Wait();
        True(!app.Connecting && app.Syncing.Planned.Count == 0 && Front == null, "Setup does not go on");
    }

    private static Task KeysAreNotInTheBackup()
    {
        using var folder = new TempFolder();
        string place = Path.Combine(folder.Path, "User");
        Services.Vault(place).Change(ways => ways with { Dropbox = "kept" });
        Same("kept", Services.Vault(place).Ways.Dropbox);
        True(NSUrl.FromFilename(place + "-keys").TryGetResource(NSUrl.IsExcludedFromBackupKey, out var left) && left is NSNumber { BoolValue: true }, "The keys would be in the backup");
        return Task.CompletedTask;
    }
}
