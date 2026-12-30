namespace DailyFinds;

internal enum PreviewEnd { Playing, Stopped, None, Unreachable }

/// <summary>What can be done with a pick, for the Mac and Linux apps. The windows themselves are made by each.</summary>
internal sealed partial class MainWindow
{
    private string? fullOffered;
    private DateOnly announced;
    private DateTime nextCheck;
    private Version? told;
    private bool checking, offeredLater;

    private Pick? Chosen()
    {
        if (Entry?.Pick is { } pick) return pick;
        Say(Entry == null || Active != Today ? "Nothing is selected." : "This one has not been found yet.");
        return null;
    }

    private void Listened(PickEntry entry)
    {
        if (starting == null && !entry.OnThisDay && entry.Date == App.Days.Today && Current != Finds && Services.Try(() => App.Library.MarkActive(entry.Date)) is var trouble) Report(trouble);
    }

    private string? lastTrouble;
    /// <summary>Says a problem with saving only once, until it is over.</summary>
    private void Report(string? trouble)
    {
        if (trouble == lastTrouble) return;
        lastTrouble = trouble;
        if (trouble != null) Say(trouble);
    }

    internal async void TogglePreview() => await Preview();

    internal async Task Preview()
    {
        if (Chosen() is not { } pick || Entry is not { } entry) return;
        if (fullOffered == pick.Id && (starting?.Status ?? Status).StartsWith("No preview found.", StringComparison.Ordinal)) { OpenFull(); return; }
        bool same = Previews.Id == pick.Id;
        StopPreview();
        if (same) return;
        Write(ShareText.Looking(pick));
        var playing = Previews.Play(pick, App.Library.Choices.Lyrics);
        // A look in every alphabet can take a while, and silence would sound as if nothing happened.
        if (await Task.WhenAny(playing, Task.Delay(4000)) != playing && Previews.Id == pick.Id) Speak(ShareText.StillLooking(pick));
        switch (await playing)
        {
            case PreviewEnd.Playing:
                // The song's own name is already known, so only say what an artist or album is playing.
                if (pick.Kind == PickKind.Song) Write("Playing " + Previews.Title); else Say("Playing " + Previews.Title);
                Listened(entry);
                break;
            case PreviewEnd.None:
                fullOffered = pick.Id;
                var (what, platform, exact) = App.Lists.Whole(pick);
                Say($"No preview found. Press {ReturnKey} again " + (exact ? $"for {what} on {platform}." : $"to search {platform} for {what}."));
                break;
            case PreviewEnd.Unreachable: Say("The preview could not be reached. Try again in a moment."); break;
        }
    }

    internal void StopPreview()
    {
        Previews.Stop();
        ClearOld();
    }

    private void ClearOld()
    {
        static bool Old(string text) => ShareText.IsLooking(text) || text.StartsWith("Playing ", StringComparison.Ordinal);
        if (Old(Status)) ShowStatus("");
        if (starting != null && Old(starting.Status)) starting.Status = "";
    }

    private void OpenShop(PlatformLink link)
    {
        OpenLink(link, link.Opened);
    }

    private Pick Linked(Pick pick) => App.Lists.Linked(pick);

    internal void Donate() => Write(OpenAddress(AppInfo.Donate) ? AppInfo.DonateOpened : "The donation page could not be opened. It is " + AppInfo.Donate.AbsoluteUri);

    private void OpenLink(PlatformLink link, string said)
    {
        if (Entry is not { } entry) return;
        if (!OpenAddress(link.Address)) { Say("Your browser could not be opened."); return; }
        Write(said);
        Listened(entry);
    }

    internal void OpenFull() { if (Chosen() is { } pick) Open(Platforms.Full(App.Library.Choices, Linked(pick))); }
    internal void OpenDefault() => Open(App.Library.Choices.DefaultPlatform);

    private void Open(string platform)
    {
        if (Chosen() is not { } pick) return;
        var link = Platforms.For(platform, Linked(pick));
        OpenLink(link, link.Exact ? $"Opened in {platform}." : $"Searching {platform}.");
    }

    /// <summary>Saves something the user asked for, or explains why it could not.</summary>
    private bool Saved(Action save)
    {
        if (Services.Try(save) is not { } trouble) return true;
        Tell("Not saved", trouble);
        return false;
    }

    internal void SaveFind()
    {
        if (Chosen() is not { } pick || Entry is not { } entry) return;
        if (AskNote(Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName), App.Library.Find(pick)?.Note ?? "") is not { } note) return;
        bool added = false;
        if (!Saved(() => added = App.Library.Keep(pick, entry.Date, note))) return;
        if (Current == Finds) ShowFinds();
        Say(added ? "Saved to Finds." : "Note saved.");
    }

    internal void RemoveFind()
    {
        if (starting != null || Current != Finds || Entry?.Find is not { } find) return;
        if (!Ask("Remove from Finds?", Picker.NameOf(find.Pick.Kind, find.Pick.Title, find.Pick.ArtistName), "Remove")) return;
        if (!Saved(() => App.Library.Remove(find.Pick))) return;
        ShowFinds();
        Focus(Finds);
        Say("Removed.");
    }

    internal void NeverAgain()
    {
        if (Chosen() is not { } pick) return;
        if (pick is { Kind: PickKind.Artist, ArtistIds.Count: 0, GenreId: "" }) { Say("There is not enough to go on here, so this artist cannot be kept away."); return; }
        if (AskBlock(pick) is not { } block || !Saved(() => App.Library.Never(block))) return;
        App.Forget();
        Say($"Never again, from your next new picks: {block.Name}. You can undo this in Settings.");
        if (started) _ = App.Work();
    }

    internal void Share()
    {
        if (Chosen() is not { } pick) return;
        Copy(ShareText.For(pick, Platforms.Sharing(App.Library.Choices.DefaultPlatform, Linked(pick))).ReplaceLineEndings("\n"));
        Say("Copied.");
    }

    /// <summary>Copies one message that anyone can read, and that a friend's copy of the app can add to Finds.</summary>
    internal void Send()
    {
        if (Chosen() is not { } pick) return;
        string note = Entry!.Find is { From: null } find ? find.Note : App.Library.OwnNote(pick);
        if (AskSend(Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName), note, App.Library.Choices.SenderName) is not { } answer) return;
        if (answer.From != App.Library.Choices.SenderName) Services.Try(() => App.Library.SaveChoices(App.Library.Choices with { SenderName = answer.From }));
        Copy(FindMessage.Write(pick, answer.Note, answer.From, Platforms.Sharing(App.Library.Choices.DefaultPlatform, Linked(pick))).ReplaceLineEndings("\n"));
        Say("Copied. Paste it into a text, email or chat to your friend.");
    }

    internal void AddFromFriend()
    {
        if (FindMessage.Read(Paste(), App.Genres, App.Countries) is not { } got) { Tell("Add a find from a friend", "No find was found in what you copied. Copy your friend's whole message, down to its last line, and then choose this again."); return; }
        string name = Picker.NameOf(got.Pick.Kind, got.Pick.Title, got.Pick.ArtistName), from = got.From == "" ? "a friend" : got.From;
        if (App.Library.HasFind(got.Pick)) { Say($"{name} is already in your finds."); return; }
        if (!Ask("Add this to your finds?", $"{ShareText.Line(got.Pick)}\nFrom {from}{(got.Note == "" ? "" : ", who says: " + got.Note)}", "Add")) return;
        if (!Saved(() => App.Library.SaveFinds(App.Library.Finds.Append(new(got.Pick, App.Days.Today, got.Note, from))))) return;
        if (Current == Finds) ShowFinds();
        Say($"Added to Finds: {name}, from {from}.");
    }

    // ---- About artists ----

    /// <summary>Looks up the artist of a pick the user stays on.</summary>
    private async void Reading(Pick pick)
    {
        if (!started) return;
        await Task.Delay(600);
        if (Entry?.Pick == pick) await App.Learn([pick]);
    }

    private void LearnToday() { if (started) _ = App.Learn([.. Today.Entries.Select(entry => entry.Pick).OfType<Pick>()]); }

    /// <summary>A warning that came after the music was shown is put in the lists, and said when it is about the pick someone is on.</summary>
    internal void Learned(string? warning)
    {
        if (warning != null)
        {
            string? before = Entry?.Text;
            if (App.Library.Day(shown) is { } day) Today.Show(App.Lists.Today(day, shown));
            if (Current == Finds) ShowFinds(); else if (Current == History) ShowHistory();
            if (Entry is { Pick: { } pick } entry && entry.Text != before && AiMusic.Label(AiMusic.Of(pick, App.Library)) is { } text) Say($"{pick.ArtistName}: {text}.");
        }
        foreach (var page in Pages) page.ShowDetails();
    }

    // ---- The day ----

    /// <summary>Says once that a new day can be opened, when its picks are there or the search for them has ended.</summary>
    internal void AnnounceNewDay()
    {
        var today = App.Days.Today;
        if (today <= shown || today == announced || !Visible || Busy) return;
        DayPicks? day = null;
        string? trouble = Services.Try(() => day = App.Days.Ready());
        Report(trouble);
        if (trouble != null) return;
        if (day?.Date != today || day.Missing().Any() && App.Working) return;
        announced = today;
        News(NewDayText);
    }

    internal void Filled(DayPicks day)
    {
        AnnounceNewDay();
        if (day.Date != shown) return;
        bool waiting = Today.Entries.Any(entry => entry.Pick == null && !entry.OnThisDay);
        Today.Show(App.Lists.Today(day, day.Date));
        LearnToday();
        if (waiting && !day.Missing().Any()) News("All of today's picks are here.");
    }

    internal void ShowToday()
    {
        DayPicks? day = null;
        string? trouble = Services.Try(() => day = App.Days.Ready());
        shown = day?.Date ?? App.Days.Today;
        Today.Show(App.Lists.Today(day, shown), true);
        LearnToday();
        if (trouble != null) Say(trouble);
    }

    // ---- Syncing ----

    /// <summary>The ways of syncing that were ticked in the first setup.</summary>
    internal IReadOnlyList<SyncWay> FirstSync { get; init; } = [];

    /// <summary>Connects what was ticked in setup, and then looks for music.</summary>
    private void SyncThenWork()
    {
        if (FirstSync.Count == 0) { _ = App.Work(); return; }
        App.Connecting = true;
        _ = App.Syncing.Start();
        Services.Post(() =>
        {
            try { ShowSyncing(FirstSync); }
            finally { App.Connecting = false; }
            _ = App.Work();
        });
    }

    internal void ShowSyncing(IReadOnlyList<SyncWay> connect)
    {
        var window = new SyncWindow(App.Syncing, OpenAddress, connect);
        App.Harmless = true;
        try { window.Run(); }
        finally { App.Harmless = false; }
    }

    /// <summary>Another device sent something new.</summary>
    private void Received(bool today)
    {
        if (today && App.Library.Day(shown) is { } day) { Today.Show(App.Lists.Today(day, shown)); LearnToday(); }
        else if (today) ShowToday();
        if (Current == Finds) ShowFinds(); else if (Current == History) ShowHistory();
        App.Forget();
        if (started) _ = App.Work();
    }

    // ---- New versions ----

    /// <summary>What an update changed. It waits until the window is there, and is told once.</summary>
    internal string? Changes { get; set; }

    private void ShowNews()
    {
        if (Changes is not { } text || !started || !Visible) return;
        Changes = null;
        Tell(WhatsNew.Title, text);
    }

    internal async Task CheckForUpdates(bool asked)
    {
        if (checking && asked) { Say("Already checking for updates."); return; }
        if (checking || !asked && (DateTime.UtcNow < nextCheck || !App.Library.Choices.CheckUpdates)) return;
        checking = true;
        // Once a day, or sooner when GitHub could not be reached.
        nextCheck = DateTime.UtcNow.AddDays(1);
        try
        {
            if (asked) Say("Checking for updates.");
            var offer = await App.CheckUpdate();
            if (offer == null) { if (asked) Say($"You have the newest version, {Services.Version}."); return; }
            if (!asked && (offer.Version == told || !InFront || Busy || starting != null))
            {
                // Not while someone is busy. It is offered at a later look.
                if (offer.Version != told) nextCheck = DateTime.UtcNow.AddMinutes(10);
                return;
            }
            bool first = told == null && !offeredLater;
            told = offer.Version;
            if (!asked && !first) { Say($"Version {offer.Version} is available. Choose Check for Updates in the {UpdateMenu} menu."); return; }
            if (Offer($"Version {offer.Version} is available", WhatsNew.Plain(offer.Notes) + $"\n\nThe download opens in your browser. {HowToUpdate} Your finds and settings are kept."))
                Write(OpenAddress(offer.Download) ? "The download opened in your browser." : "Your browser could not be opened.");
        }
        catch (SourceException)
        {
            nextCheck = DateTime.UtcNow.AddMinutes(10);
            if (asked) Say("GitHub could not be reached. Try again in a moment.");
        }
        catch (OperationCanceledException) { }
        finally { checking = false; if (!asked) offeredLater = true; }
    }

    // ---- Closing ----

    /// <summary>Quit or keep running, or null when the window stays open after all.</summary>
    private OnClose? HowToClose() => DailyFinds.Closing.Decide(App.Library.Choices, AskClosing, next => Saved(() => App.Library.SaveChoices(next)));
}
