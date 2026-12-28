namespace DailyFinds;

/// <summary>Everything that can be done with a pick, for its own page and for TalkBack's actions on its row.</summary>
internal static class PickMenu
{
    internal enum Place { Today, Finds, History, Start }

    internal const string Finding = "Finding a preview...", Still = "Still looking for a preview.";

    /// <summary>The key stays the same when the words change.</summary>
    internal static IReadOnlyList<(string Key, string Text, Action Run)> For(Screen screen, PickEntry entry, Place place)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        var linked = app.Lists.Linked(pick);
        var main = Platforms.For(app.Library.Choices.DefaultPlatform, linked);
        var (what, full, exact) = app.Lists.Whole(pick);
        var items = new List<(string, string, Action)>
        {
            ("preview", app.Previews.Id == pick.Id ? "Stop preview" : "Play preview", () => _ = Preview(screen, entry, place)),
            ("main", main.Label, () => Open(screen, entry, place, main, app.Library.Choices.DefaultPlatform))
        };
        if (full != app.Library.Choices.DefaultPlatform) items.Add(("full", exact ? $"Open {what} on {full}" : $"Search {full} for {what}", () => Open(screen, entry, place, Platforms.For(full, app.Lists.Linked(pick)), full)));
        items.Add(("else", "Open somewhere else", () => Elsewhere(screen, entry, place)));
        items.Add(("support", "Support the artist", () => Support(screen, entry, place)));
        items.Add(("keep", app.Library.Find(pick) == null ? "Save to Finds" : "Edit note", () => Keep(screen, entry)));
        if (place != Place.Start) items.Add(("start", "Where to start with this artist", () => StartActivity.Open(screen, pick)));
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

    private static async Task Preview(Screen screen, PickEntry entry, Place place)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        if (app.Previews.Id == pick.Id) { app.Previews.Stop(); return; }
        var looking = app.Previews.Play(pick, app.Library.Choices.Lyrics);
        screen.Say(Finding);
        // Silence would sound as if nothing happened.
        if (await Task.WhenAny(looking, Task.Delay(5000)) != looking && screen.Line.StartsWith(Finding, StringComparison.Ordinal)) screen.Say(Still);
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
                if (screen.IsFinishing || screen.IsDestroyed) return;
                // Never on top of something else, such as a note that is being written.
                if (!screen.HasWindowFocus) { screen.Say("No preview found."); return; }
                var (what, platform, exact) = app.Lists.Whole(pick);
                screen.Box("No preview found", exact ? $"You can hear {what} on {platform} instead." : $"You can search {platform} for {what} instead.")
                    .SetPositiveButton(exact ? "Open " + platform : "Search " + platform, (_, _) => Open(screen, entry, place, Platforms.For(platform, app.Lists.Linked(pick)), platform))!
                    .SetNegativeButton("Close", (_, _) => { })!.Show();
                break;
        }
    }

    private static void Open(Screen screen, PickEntry entry, Place place, PlatformLink link, string platform) =>
        Go(screen, entry, place, link, link.Exact ? $"Opened in {platform}." : $"Searching {platform}.");

    private static void Go(Screen screen, PickEntry entry, Place place, PlatformLink link, string said)
    {
        if (!screen.Browse(link.Address)) { screen.Say("Nothing on this phone can open that link."); return; }
        screen.Write(said);
        Listened(screen, entry, place);
    }

    private static void Elsewhere(Screen screen, PickEntry entry, Place place)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        var linked = app.Lists.Linked(pick);
        var mine = app.Library.Choices.Platforms.Select(platform => (Link: Platforms.For(platform, linked), Said: ""));
        var links = mine.Concat(Platforms.Others(app.Library.Choices, linked, app.Lists.Pages(pick)).Select(link => (Link: link, Said: app.Lists.OpenedText(link))));
        screen.Choose("Open somewhere else", [.. links.Select(row => (row.Link.Label, (Action)(() => Go(screen, entry, place, row.Link, row.Said == "" ? row.Link.Label + "." : row.Said))))]);
    }

    private static void Support(Screen screen, PickEntry entry, Place place)
    {
        var pick = entry.Pick!;
        screen.Choose("Support the artist", [.. Shops.For(pick, screen.App.Lists.Pages(pick)).Select(link => (link.Label, (Action)(() => Go(screen, entry, place, link, "Nothing is bought until you pay there."))))]);
    }

    private static void Keep(Screen screen, PickEntry entry)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        var saved = app.Library.Find(pick);
        screen.Write(saved == null ? "Save to Finds" : "Edit note", Name(pick), [("Note, optional", saved?.Note ?? "", 2000)], "Save", text =>
        {
            bool added = false;
            if (!screen.Save(() => added = app.Library.Keep(pick, entry.Date, text[0]))) return;
            screen.Say(added ? "Saved to Finds." : "Note saved.");
            screen.Reload();
        });
    }

    internal const string Removed = "Removed.";

    private static void Remove(Screen screen, PickEntry entry) =>
        screen.Box("Remove from Finds?", Name(entry.Pick!)).SetPositiveButton("Remove", (_, _) =>
        {
            var library = screen.App.Library;
            if (!screen.Save(() => library.SaveFinds(library.Finds.Where(find => find.Pick.Kind != entry.Pick!.Kind || find.Pick.Id != entry.Pick.Id)))) return;
            screen.Say(Removed);
            screen.Reload();
        })!.SetNegativeButton("Cancel", (_, _) => { })!.Show();

    private static void Share(Screen screen, Pick pick) =>
        Out(screen, "Share", ShareText.For(pick, Platforms.For(screen.App.Library.Choices.DefaultPlatform, screen.App.Lists.Linked(pick))));

    private static void Out(Screen screen, string title, string text)
    {
        var send = new Intent(Intent.ActionSend).SetType("text/plain")!.PutExtra(Intent.ExtraText, text.ReplaceLineEndings("\n"));
        if (!screen.Start(Intent.CreateChooser(send, title)!)) screen.Say("Nothing on this phone can share text.");
    }

    private static void Send(Screen screen, PickEntry entry)
    {
        var (app, pick) = (screen.App, entry.Pick!);
        string note = app.Library.OwnNote(pick);
        if (note.Length > FindMessage.MaxNote) note = note[..FindMessage.MaxNote];
        screen.Write("Send to a friend", $"{Name(pick)}\nAnyone can read the message. If your friend has the app, they can add this to their finds.",
            [("Message to your friend, optional", note, FindMessage.MaxNote), ("Your name, optional", app.Library.Choices.SenderName, FindMessage.MaxName)], "Send", text =>
        {
            if (text[1] != app.Library.Choices.SenderName) Services.Try(() => app.Library.SaveChoices(app.Library.Choices with { SenderName = text[1] }));
            Out(screen, "Send to a friend", FindMessage.Write(pick, text[0], text[1], Platforms.For(app.Library.Choices.DefaultPlatform, app.Lists.Linked(pick))));
        });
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
        bool[] on = genre ? [block.Wider, block.ListedUnder] : [block.Wider];
        string[] texts = [.. (genre ? new[] { SettingsText.Subgenres, SettingsText.ListedUnder } : [SettingsText.Collaborations]).Select(Screen.Plain)];
        var box = screen.Box($"Never again: {block.Name}").SetMultiChoiceItems(texts, on, (_, change) => on[change.Which] = change.IsChecked)!
            .SetPositiveButton(remove == null ? "Never again" : "Save", (_, _) => done(block with { Wider = on[0], ListedUnder = genre && on[1] }))!.SetNegativeButton("Cancel", (_, _) => { })!;
        if (remove != null) box.SetNeutralButton("Remove from this list", (_, _) => remove());
        box.Show();
    }

    private static void Block(Screen screen, Block block)
    {
        if (!screen.Save(() => screen.App.Library.Never(block))) return;
        screen.App.Keeper.Forget();
        _ = screen.App.Keeper.Work();
        screen.Say($"Never again, from your next new picks: {block.Name}. You can undo this in Settings.");
    }
}
