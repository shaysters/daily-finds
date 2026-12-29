namespace DailyFinds;

/// <summary>One pick: what it is, and a button for everything that can be done with it.</summary>
[Activity(ConfigurationChanges = Kept)]
public sealed class PickActivity : Screen
{
    // Android can end the app and bring back only its last screen. Then there is nothing to show here.
    private static readonly Dictionary<string, (PickEntry Entry, PickMenu.Place Place)> open = [];
    private readonly List<(string Key, Button Button)> made = [];
    private PickEntry entry = null!;
    private PickMenu.Place place;
    private LinearLayout details = null!, buttons = null!;
    private TextView title = null!;

    protected override string? HasStop => entry?.Pick?.Id;

    internal static void Open(Screen from, PickEntry entry, PickMenu.Place place)
    {
        // Each page has its own number, so an earlier page that is made again still shows its own pick.
        string key = Guid.NewGuid().ToString("N");
        open[key] = (entry, place);
        from.StartActivity(new Intent(from, typeof(PickActivity)).PutExtra("page", key));
    }

    protected override void Build()
    {
        if (!open.TryGetValue(Intent?.GetStringExtra("page") ?? "", out var given)) { Finish(); return; }
        (entry, place) = given;
        Title = entry.OnThisDay ? "On this day" : entry.Pick!.Kind.ToString();
        var column = Scroll(Body);
        column.AddView(title = Heading(entry.Text));
        column.AddView(details = Column());
        column.AddView(buttons = Column());
        Refresh();
        _ = App.Learn([entry.Pick!]);
    }

    protected override void OnDestroy()
    {
        if (IsFinishing) open.Remove(Intent?.GetStringExtra("page") ?? "");
        base.OnDestroy();
    }

    protected override void Refresh()
    {
        if (entry == null) return;
        var pick = entry.Pick!;
        // The rest of the row, such as a date or a note, stays as it was opened.
        string text = entry.Find != null ? App.Lists.Row(pick) : App.Lists.Row(pick, entry.OnThisDay ? "On this day" : null);
        if (title.Text != text) title.Text = text;
        var find = entry.Find == null ? null : App.Library.Find(pick);
        string[] lines = [.. new[] { find == null ? null : $"{(find.From == null ? "Found" : $"Added from {find.From}")} on {find.Found:D}.", find is { Note: not "" } ? "Note: " + find.Note : null }
            .Concat(PickLists.Whole(App.Lists.Details(find?.From == null ? pick : pick with { Reason = "" }), App.AboutText(pick)).Split("\r\n")).OfType<string>()];
        Fit(details, lines, Text);
        var items = PickMenu.For(this, entry, place);
        // A button never turns into another one, because someone may be about to press it.
        foreach (var gone in made.Where(row => items.All(item => item.Key != row.Key)).ToArray()) { buttons.RemoveView(gone.Button); made.Remove(gone); }
        for (int at = 0; at < items.Count; at++)
        {
            if (at == made.Count || made[at].Key != items[at].Key)
            {
                var next = Button(items[at].Text, () => { });
                buttons.AddView(next, at);
                made.Insert(at, (items[at].Key, next));
            }
            var button = made[at].Button;
            if (button.Text != items[at].Text) button.Text = items[at].Text;
            button.SetOnClickListener(new Tap(items[at].Run));
        }
    }

    /// <summary>Changes only what is different, so TalkBack stays where it is.</summary>
    private static void Fit(LinearLayout into, string[] texts, Func<string, TextView> make)
    {
        while (into.ChildCount > texts.Length) into.RemoveViewAt(into.ChildCount - 1);
        for (int at = 0; at < texts.Length; at++)
        {
            if (at == into.ChildCount) into.AddView(make(texts[at]));
            else if (into.GetChildAt(at) is TextView view && view.Text != texts[at]) view.Text = texts[at];
        }
    }

    internal override void Reload()
    {
        if (entry.Find != null && App.Library.Find(entry.Pick!) == null) { if (Line == PickMenu.Removed) MainActivity.Leaving = Line; Finish(); return; }
        Refresh();
    }
}

internal sealed class Tap(Action run) : Java.Lang.Object, View.IOnClickListener
{
    public void OnClick(View? view) => run();
}

/// <summary>An artist's best-known songs and albums.</summary>
[Activity(ConfigurationChanges = Kept)]
public sealed class StartActivity : Screen
{
    private static readonly Dictionary<string, Pick> open = [];
    private readonly CancellationTokenSource closing = new();

    internal static void Open(Screen from, Pick pick)
    {
        string key = Guid.NewGuid().ToString("N");
        open[key] = pick;
        from.StartActivity(new Intent(from, typeof(StartActivity)).PutExtra("page", key));
    }

    protected override async void Build()
    {
        if (!open.TryGetValue(Intent?.GetStringExtra("page") ?? "", out var pick)) { Finish(); return; }
        string name = pick.MainArtist ?? pick.ArtistName;
        Title = "Where to start with " + name;
        var column = Scroll(Body);
        var status = Text("Looking for their best-known music...");
        status.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        column.AddView(status);
        IReadOnlyList<Pick> found = [];
        string? trouble = null;
        try { found = await Task.Run(() => App.Guide.WhereToStart(pick, App.Library.Choices.Lyrics, closing.Token)); }
        catch (OperationCanceledException) { return; }
        catch (Exception) { trouble = "This could not be looked up right now. Go back and try again in a moment."; }
        if (IsDestroyed) return;
        int songs = found.Count(row => row.Kind == PickKind.Song), albums = found.Count - songs;
        status.Text = trouble ?? (found.Count == 0 ? $"Nothing certain was found for {name}. This comes from Deezer, which does not have everyone."
            : $"{songs} {(songs == 1 ? "song" : "songs")} and {albums} {(albums == 1 ? "album" : "albums")}.");
        foreach (var row in found)
        {
            var view = new PickRow(this, PickMenu.Place.Start);
            view.Show(new($"{row.Kind}: {row.Title}", App.Days.Today, row));
            column.AddView(view);
        }
    }

    protected override void OnDestroy() { closing.Cancel(); if (IsFinishing) open.Remove(Intent?.GetStringExtra("page") ?? ""); base.OnDestroy(); }
}

/// <summary>A page of text.</summary>
[Activity(ConfigurationChanges = Kept)]
public sealed class TextActivity : Screen
{
    internal static void Open(Screen from, string title, string text) =>
        from.StartActivity(new Intent(from, typeof(TextActivity)).PutExtra("title", title).PutExtra("text", text));

    protected override void Build()
    {
        Title = Intent!.GetStringExtra("title");
        var column = Scroll(Body);
        // Each part under its own heading is quicker to move through than one long text.
        foreach (string line in (Intent.GetStringExtra("text") ?? "").ReplaceLineEndings("\n").Split('\n').Where(line => line.Trim() != ""))
            column.AddView(line.EndsWith(':') ? Heading(line) : Text(line));
    }
}
