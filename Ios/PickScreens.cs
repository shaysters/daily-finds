namespace DailyFinds;

internal enum Place { Today, Finds, History, Start }

/// <summary>Everything that can be done with a pick, for its own page and for VoiceOver's actions on its line.</summary>
internal static class PickMenu
{
    /// <summary>A line with a pick, or a place where one is still missing.</summary>
    internal static Row Line(Screen screen, PickEntry entry, Place place)
    {
        // On Today, the line someone is waiting on is the one that fills in.
        string line = entry.OnThisDay ? "On this day" : entry.Pick?.Kind.ToString() ?? entry.Text.Split(':')[0];
        if (entry.Pick is not { } pick) return new(line, entry.Text);
        return new(place == Place.Today ? line : $"{entry.Date.DayNumber} {pick.Kind} {pick.Id} {entry.OnThisDay} {entry.Find?.Found.DayNumber}", entry.Text, RowKind.Pick, () => screen.Push(new PickScreen(screen.App, entry, place)))
        {
            Actions = () => [.. For(screen, entry, place).Select(item => (item.Text, item.Run))]
        };
    }

    /// <summary>The key stays the same when the words change.</summary>
    internal static IReadOnlyList<(string Key, string Text, Action Run)> For(Screen screen, PickEntry entry, Place place)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        var linked = app.Lists.Linked(pick);
        string mine = app.Library.Choices.DefaultPlatform;
        var main = Platforms.For(mine, linked);
        var (what, full, exact) = app.Lists.Whole(pick);
        var items = new List<(string, string, Action)>
        {
            ("preview", app.Previews.Id == pick.Id ? "Stop preview" : "Play preview", () => _ = Preview(screen, entry, place)),
            ("main", main.Label, () => Open(screen, entry, place, main, mine))
        };
        if (full != mine) items.Add(("full", exact ? $"Open {what} on {full}" : $"Search {full} for {what}", () => Open(screen, entry, place, Platforms.For(full, app.Lists.Linked(pick)), full)));
        items.Add(("else", "Open somewhere else", () => Elsewhere(screen, entry, place)));
        items.Add(("support", "Support the artist", () => Support(screen, entry, place)));
        items.Add(("keep", app.Library.Find(pick) == null ? "Save to Finds" : "Edit note", () => Keep(screen, entry)));
        if (place != Place.Start) items.Add(("start", "Where to start with this artist", () => screen.Push(new StartScreen(app, pick))));
        items.Add(("share", "Share", () => Share(screen, pick)));
        items.Add(("send", "Send to a friend", () => Send(screen, entry)));
        if (place != Place.Start && (pick.Kind != PickKind.Artist || pick.ArtistIds.Count > 0 || pick.GenreId != "")) items.Add(("never", "Never again", () => Never(screen, pick)));
        if (entry.Find != null) items.Add(("remove", "Remove from Finds", () => Remove(screen, entry)));
        return items;
    }

    private static string Name(Pick pick) => Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName);

    private static void Listened(Screen screen, PickEntry entry, Place place)
    {
        var app = screen.App;
        if (place is Place.Today or Place.History && !entry.OnThisDay && entry.Date == app.Days.Today) Services.Try(() => app.Library.MarkActive(entry.Date));
    }

    internal static async Task Preview(Screen screen, PickEntry entry, Place place)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        if (app.Previews.Id == pick.Id) { app.Previews.Stop(); return; }
        var looking = app.Previews.Play(pick, app.Library.Choices.Lyrics);
        screen.Say(ShareText.Looking(pick));
        // Silence would sound as if nothing happened.
        if (await Task.WhenAny(looking, Task.Delay(5000)) != looking && ShareText.IsLooking(screen.Line)) screen.Say(ShareText.StillLooking(pick));
        switch (await looking)
        {
            case PreviewEnd.Playing:
                screen.Write("Playing " + app.Previews.Title);
                Listened(screen, entry, place);
                break;
            case PreviewEnd.Unreachable: screen.Say("The preview could not be reached. Try again in a moment."); break;
            case PreviewEnd.Busy: screen.Say("Another app is using the sound right now."); break;
            case PreviewEnd.None:
                screen.Write("");
                // Never on top of something else, such as a note that is being written.
                if (!screen.InFront) { app.Speak("No preview found."); return; }
                var (what, platform, exact) = app.Lists.Whole(pick);
                screen.Box("No preview found", exact ? $"You can hear {what} on {platform} instead." : $"You can search {platform} for {what} instead.",
                    exact ? "Open " + platform : "Search " + platform, () => Open(screen, entry, place, Platforms.For(platform, app.Lists.Linked(pick)), platform), "Close");
                break;
        }
    }

    private static void Open(Screen screen, PickEntry entry, Place place, PlatformLink link, string platform) =>
        _ = Go(screen, entry, place, link, link.Exact ? $"Opened in {platform}." : $"Searching {platform}.");

    private static async Task Go(Screen screen, PickEntry entry, Place place, PlatformLink link, string said)
    {
        if (!await screen.Browse(link.Address)) { screen.Say("That link could not be opened."); return; }
        screen.Write(said);
        Listened(screen, entry, place);
    }

    private static void Elsewhere(Screen screen, PickEntry entry, Place place)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        var linked = app.Lists.Linked(pick);
        var mine = app.Library.Choices.Platforms.Select(platform => (Link: Platforms.For(platform, linked), Said: ""));
        var links = mine.Concat(Platforms.Others(app.Library.Choices, linked, app.Lists.Pages(pick)).Select(link => (Link: link, Said: app.Lists.OpenedText(link))));
        screen.Choose("Open somewhere else", [.. links.Select(row => (row.Link.Label, (Action)(() => _ = Go(screen, entry, place, row.Link, row.Said == "" ? row.Link.Label + "." : row.Said))))]);
    }

    private static void Support(Screen screen, PickEntry entry, Place place)
    {
        var pick = entry.Pick!;
        screen.Choose("Support the artist", [.. Shops.For(pick, screen.App.Lists.Pages(pick)).Select(link => (link.Label, (Action)(() => _ = Go(screen, entry, place, link, "Nothing is bought until you pay there."))))]);
    }

    private static void Keep(Screen screen, PickEntry entry)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        var saved = app.Library.Find(pick);
        screen.Show(new UINavigationController(new WriteScreen(saved == null ? "Save to Finds" : "Edit note", Name(pick), [("Note, optional", saved?.Note ?? "", 2000)], "Save", text =>
        {
            bool added = false;
            if (!screen.Save(() => added = app.Library.Keep(pick, entry.Date, text[0]))) return;
            screen.Say(added ? "Saved to Finds." : "Note saved.");
            screen.Reload();
        })));
    }

    internal const string Removed = "Removed.";

    private static void Remove(Screen screen, PickEntry entry) => screen.Box("Remove from Finds?", Name(entry.Pick!), "Remove", () =>
    {
        var library = screen.App.Library;
        int at = screen is FindsScreen ? screen.Parts[^1].Rows.ToList().FindIndex(row => row.Key == Line(screen, entry, Place.Finds).Key) : -1;
        if (!screen.Save(() => library.SaveFinds(library.Finds.Where(find => find.Pick.Kind != entry.Pick!.Kind || find.Pick.Id != entry.Pick.Id)))) return;
        screen.Say(Removed);
        screen.Reload();
        // Its line is gone, so VoiceOver goes to the one that took its place.
        if (at >= 0) screen.Focus(screen.Parts.Count - 1, Math.Min(at, screen.Parts[^1].Rows.Count - 1));
    }, "Cancel");

    private static void Share(Screen screen, Pick pick) =>
        Out(screen, new NSString(ShareText.For(pick, Platforms.Sharing(screen.App.Library.Choices.DefaultPlatform, screen.App.Lists.Linked(pick))).ReplaceLineEndings("\n")));

    /// <summary>Apple's own share sheet.</summary>
    internal static void Out(Screen screen, NSObject what, Action<bool>? done = null)
    {
        var sheet = new UIActivityViewController([what], null);
        if (done != null) sheet.CompletionWithItemsHandler = (_, completed, _, _) => done(completed);
        // An iPad has to know where it comes from.
        if (sheet.PopoverPresentationController is { } place && screen.View is { } view)
        {
            place.SourceView = view;
            place.SourceRect = new(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 1, 1);
            place.PermittedArrowDirections = 0;
        }
        screen.Show(sheet);
    }

    private static void Send(Screen screen, PickEntry entry)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        string note = app.Library.OwnNote(pick);
        if (note.Length > FindMessage.MaxNote) note = note[..FindMessage.MaxNote];
        screen.Show(new UINavigationController(new WriteScreen("Send to a friend", $"{Name(pick)}\nAnyone can read the message. If your friend has the app, they can add this to their finds.",
            [("Message to your friend, optional", note, FindMessage.MaxNote), ("Your name, optional", app.Library.Choices.SenderName, FindMessage.MaxName)], "Send", text =>
        {
            if (text[1] != app.Library.Choices.SenderName) Services.Try(() => app.Library.SaveChoices(app.Library.Choices with { SenderName = text[1] }));
            Out(screen, new NSString(FindMessage.Write(pick, text[0], text[1], Platforms.Sharing(app.Library.Choices.DefaultPlatform, app.Lists.Linked(pick))).ReplaceLineEndings("\n")));
        })));
    }

    // ---- Never again ----

    private static void Never(Screen screen, Pick pick)
    {
        var options = new List<(string, Action)>();
        if (pick.Kind != PickKind.Artist)
            options.Add(($"Just this {pick.Kind.ToString().ToLowerInvariant()}: {Name(pick)}", () => Block(screen, new(pick.Kind == PickKind.Song ? BlockTarget.Song : BlockTarget.Album, pick.Id, Name(pick)))));
        string artist = pick.MainArtist ?? pick.ArtistName;
        if (pick.ArtistIds.Count > 0) options.Add(("This artist: " + artist, () => Wider(screen, new(BlockTarget.Artist, pick.ArtistIds[0], artist), block => Block(screen, block))));
        if (pick.GenreId != "") options.Add(("This genre: " + pick.GenreName, () => Wider(screen, new(BlockTarget.Genre, pick.GenreId, pick.GenreName), block => Block(screen, block))));
        screen.Choose("What should never come up again?", options);
    }

    /// <summary>How far a block of an artist or genre goes.</summary>
    internal static void Wider(Screen screen, Block block, Action<Block> done, Action? remove = null)
    {
        bool genre = block.Target == BlockTarget.Genre;
        string[] texts = [.. (genre ? new[] { SettingsText.Subgenres, SettingsText.ListedUnder } : [SettingsText.Collaborations]).Select(Screen.Plain)];
        screen.Show(new UINavigationController(new SwitchScreen(screen.App, $"Never again: {block.Name}", texts, genre ? [block.Wider, block.ListedUnder] : [block.Wider], remove == null ? "Never again" : "Save",
            on => done(block with { Wider = on[0], ListedUnder = genre && on[1] }), remove == null ? null : ("Remove from this list", remove))));
    }

    private static void Block(Screen screen, Block block)
    {
        if (!screen.Save(() => screen.App.Library.Never(block))) return;
        screen.App.Keeper.Forget();
        _ = screen.App.Keeper.Work();
        screen.Say($"Never again, from your next new picks: {block.Name}. You can undo this in Settings.");
    }
}

/// <summary>One pick: what it is, and a button for everything that can be done with it.</summary>
internal sealed class PickScreen(Services app, PickEntry entry, Place place) : Screen(app, entry.OnThisDay ? "On this day" : entry.Pick!.Kind.ToString())
{
    private bool learned;
    protected override string? HasStop => entry.Pick!.Id;

    protected override void Came() { if (learned) return; learned = true; _ = App.Learn([entry.Pick!]); }
    protected override bool Magic() { _ = PickMenu.Preview(this, entry, place); return true; }

    protected override IReadOnlyList<Part> Build()
    {
        var pick = entry.Pick!;
        var find = entry.Find == null ? null : App.Library.Find(pick);
        string[] lines = [.. new[] { find == null ? null : $"{(find.From == null ? "Found" : $"Added from {find.From}")} on {find.Found:D}.", find is { Note: not "" } ? "Note: " + find.Note : null }
            .Concat(PickLists.Whole(App.Lists.Details(find?.From == null ? pick : pick with { Reason = "" }), App.AboutText(pick)).Split("\r\n")).OfType<string>()];
        return
        [
            new(entry.Find != null ? App.Lists.Row(pick) : App.Lists.Row(pick, entry.OnThisDay ? "On this day" : null), [.. lines.Select((text, at) => new Row("line " + at, text))]),
            new("", [.. PickMenu.For(this, entry, place).Select(item => new Row(item.Key, item.Text, RowKind.Button, item.Run))])
        ];
    }

    internal override void Reload()
    {
        if (entry.Find == null || App.Library.Find(entry.Pick!) != null) { Refresh(); return; }
        // Whatever this page had to say goes along to the list.
        string said = Line;
        var under = NavigationController?.ViewControllers is { Length: > 1 } all ? all[^2] as Screen : null;
        NavigationController?.PopViewController(true);
        if (said == PickMenu.Removed) under?.Write(said);
    }
}

/// <summary>An artist's best-known songs and albums.</summary>
internal sealed class StartScreen(Services app, Pick pick) : Screen(app, "Where to start with " + (pick.MainArtist ?? pick.ArtistName))
{
    private readonly CancellationTokenSource closing = new();
    private IReadOnlyList<Pick> found = [];
    private string status = "Looking for their best-known music...";
    private bool asked;

    protected override IReadOnlyList<Part> Build() =>
        [new("", [new("status", status), .. found.Select(row => PickMenu.Line(this, new($"{row.Kind}: {row.Title}", App.Days.Today, row), Place.Start))])];

    protected override async void Came()
    {
        if (asked) return;
        asked = true;
        string name = pick.MainArtist ?? pick.ArtistName;
        string? trouble = null;
        try { found = await Task.Run(() => App.Guide.WhereToStart(pick, App.Library.Choices.Lyrics, closing.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Exception) { trouble = "This could not be looked up right now. Go back and try again in a moment."; }
        if (closing.IsCancellationRequested) return;
        int songs = found.Count(row => row.Kind == PickKind.Song), albums = found.Count - songs;
        status = trouble ?? (found.Count == 0 ? $"Nothing certain was found for {name}. This comes from Deezer, which does not have everyone."
            : $"{songs} {(songs == 1 ? "song" : "songs")} and {albums} {(albums == 1 ? "album" : "albums")}.");
        Refresh();
        if (OnScreen) App.Speak(status);
    }

    public override void ViewDidDisappear(bool animated)
    {
        if (IsMovingFromParentViewController) closing.Cancel();
        base.ViewDidDisappear(animated);
    }
}
