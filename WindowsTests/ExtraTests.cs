namespace DailyFinds;

/// <summary>About the artist, where to start, the journey, and finds between friends.</summary>
public class ExtraTests
{
    private static Desk Open() => new(desk => desk.Library.AddDay(Desk.Day()));

    private static void Select(PickList list, int index)
    {
        _ = list.Handle;
        foreach (ListViewItem item in list.Items) item.Selected = item.Index == index;
    }

    [Fact]
    public void TheArtistIsAddedWithoutMovingTheReader() => Sta.Run(() =>
    {
        using var desk = Open();
        var page = desk.Form.Today;
        Select(page.List, 0);
        page.ShowDetails();
        _ = page.Details.Handle;
        page.Details.Select(7, 0);
        string before = page.Details.Text;
        desk.Form.Learn([page.List.Selected!.Pick!]).Wait();
        Assert.Equal(before + "\r\nAbout Artist: Group from Ghana, active since 1979. A band.", page.Details.Text);
        Assert.Equal(7, page.Details.SelectionStart);
        Select(page.List, 1);
        page.ShowDetails();
        Assert.DoesNotContain("Group from Ghana", page.Details.Text);
    });

    private static Pick Known(PickKind kind, string title) => TempLibrary.Pick(kind, "deezer-" + title, title, "Someone");

    [Fact]
    public void WhereToStartWorksLikeAnyList() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Start = () => Task.FromResult<IReadOnlyList<Pick>>([Known(PickKind.Song, "Hit"), Known(PickKind.Album, "Big")]);
        desk.Form.AskNote = (name, _) => { Assert.Equal("Big by Someone", name); return "try this"; };
        desk.Form.ShowStart = dialog =>
        {
            Assert.Equal("Where to start with Someone", dialog.Text);
            Assert.Equal(["Song: Hit", "Album: Big"], dialog.List.Entries.Select(entry => entry.Text));
            Assert.Equal("Songs: 1. Albums: 1. Enter plays a preview.", dialog.Status.Text);
            Select(dialog.List, 0);
            desk.Form.Preview().Wait();
            Assert.Single(desk.Player.Played);
            Assert.Equal(MainForm.StopText, dialog.Play.Text);
            Select(dialog.List, 1);
            desk.Form.SaveFind();
            Assert.Equal("Saved to Finds.", dialog.Status.Text);
            desk.Form.OpenDefault();
        };
        Select(desk.Form.Today.List, 1);
        desk.Form.WhereToStart();
        Assert.False(desk.Player.Playing);
        Assert.Equal(("Big", "try this", new DateOnly(2026, 12, 27)), (desk.Library.Finds.Single().Pick.Title, desk.Library.Finds.Single().Note, desk.Library.Finds.Single().Found));
        Assert.Contains("Big", Uri.UnescapeDataString(desk.Opened.Single().AbsoluteUri));
        // These are not the day's picks, so they do not count for the streak or change the day.
        Assert.Empty(desk.Library.ActiveDates);
        Assert.Equal("a27", desk.Form.Today.List.Selected!.Pick!.Id);
    });

    [Theory]
    [InlineData(false, "Nothing certain was found for Someone.")]
    [InlineData(true, "This could not be looked up right now.")]
    public void NothingToStartWithIsExplained(bool broken, string start) => Sta.Run(() =>
    {
        using var desk = Open();
        if (broken) desk.Start = () => Task.FromException<IReadOnlyList<Pick>>(new SourceException("busy"));
        string? row = null;
        desk.Form.ShowStart = dialog => row = dialog.List.Entries.Single().Text;
        Select(desk.Form.Today.List, 1);
        desk.Form.WhereToStart();
        Assert.StartsWith(start, row);
    });

    [Fact]
    public void ClosingBeforeTheAnswerIsSafe() => Sta.Run(() =>
    {
        using var desk = Open();
        var answer = new TaskCompletionSource<IReadOnlyList<Pick>>();
        desk.Start = () => answer.Task;
        desk.Form.ShowStart = dialog => Assert.Equal("Looking for their best-known music...", dialog.List.Entries.Single().Text);
        Select(desk.Form.Today.List, 1);
        desk.Form.WhereToStart();
        answer.SetResult([Known(PickKind.Song, "Late")]);
        Assert.Equal("a27", desk.Form.Today.List.Selected!.Pick!.Id);
    });

    [Fact]
    public void AFindGoesFromOneFriendToTheOther() => Sta.Run(() =>
    {
        using var sam = Open();
        using var shay = Open();
        Select(sam.Form.Today.List, 2);
        sam.Form.AskSend = (name, note, from) => { Assert.Equal(("Record by Band", "", ""), (name, note, from)); return ("Loud!", "Sam"); };
        sam.Form.Send();
        Assert.StartsWith("Sam found this for you", sam.Copied);
        Assert.Equal("Sam", sam.Library.Choices.SenderName);
        shay.Pasted = "hey\n" + sam.Copied;
        string? asked = null;
        shay.Form.Ask = text => { asked = text; return true; };
        var today = shay.Form.Today.List.Entries.Select(entry => entry.Pick).ToArray();
        shay.Form.AddFromFriend();
        Assert.Contains("From Sam, who says: Loud!", asked);
        var find = shay.Library.Finds.Single();
        Assert.Equal(("Record", "Loud!", "Sam"), (find.Pick.Title, find.Note, find.From));
        shay.Form.ShowFinds();
        Assert.Equal("Album: Record by Band, 1991, dream pop, from Sam, note: Loud!", shay.Form.Finds.List.Entries.Single().Text);
        Assert.Equal(today, shay.Form.Today.List.Entries.Select(entry => entry.Pick));
        shay.Form.Ask = _ => throw new InvalidOperationException();
        shay.Form.AddFromFriend();
        Assert.Equal("Record by Band is already in your finds.", shay.Form.Status.Text);
        Assert.Single(shay.Library.Finds);
    });

    [Fact]
    public void SayingNoOrCopyingSomethingElseAddsNothing() => Sta.Run(() =>
    {
        using var desk = Open();
        string? told = null;
        desk.Form.Tell = (_, text) => told = text;
        desk.Pasted = "just a chat";
        desk.Form.AddFromFriend();
        Assert.StartsWith("No find was found in what you copied.", told);
        desk.Pasted = FindMessage.Write(TempLibrary.Pick(id: "x"), "", "", Platforms.For("Spotify", TempLibrary.Pick()));
        desk.Form.Ask = text => { Assert.Contains("From a friend", text); return false; };
        desk.Form.AddFromFriend();
        Assert.Empty(desk.Library.Finds);
        Select(desk.Form.Today.List, 0);
        desk.Form.AskSend = (_, _, _) => null;
        desk.Form.Send();
        Assert.Null(desk.Copied);
    });

    [Fact]
    public void AHalfAnswerAboutAnArtistIsShownToo() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Keeps = false;
        Select(desk.Form.Today.List, 0);
        desk.Form.Learn([desk.Form.Today.List.Selected!.Pick!]).Wait();
        Assert.Contains("Group from Ghana", desk.Form.Today.Details.Text);
    });

    [Fact]
    public void NewsIsStillThereAfterWhereToStart() => Sta.Run(() =>
    {
        using var desk = Open();
        desk.Form.OnScreen = () => true;
        desk.Form.ShowStart = dialog =>
        {
            desk.Library.AddDay(Desk.Day(28));
            desk.Go("2026-12-28T12:00:00");
            desk.Form.Tick();
            Assert.Equal(MainForm.NewDayText, dialog.Status.Text);
        };
        Select(desk.Form.Today.List, 1);
        desk.Form.WhereToStart();
        Assert.Equal(MainForm.NewDayText, desk.Form.Status.Text);
    });

    [Fact]
    public void AnArtistWithoutANumberCannotBeBlocked() => Sta.Run(() =>
    {
        using var song = new NeverAgainDialog(TempLibrary.Pick() with { ArtistIds = [] });
        Assert.Null(song.Artist);
        Assert.Equal(BlockTarget.Song, song.Chosen().Target);
        using var artist = new NeverAgainDialog(TempLibrary.Pick(PickKind.Artist) with { ArtistIds = [] });
        Assert.Equal(BlockTarget.Genre, artist.Chosen().Target);
        using var desk = new Desk(desk => desk.Library.AddDay(Desk.Day(27, TempLibrary.Pick(PickKind.Artist) with { ArtistIds = [], GenreId = "", GenreName = "" })));
        desk.Form.AskBlock = _ => throw new InvalidOperationException();
        Select(desk.Form.Today.List, desk.Form.Today.List.Entries.ToList().FindIndex(entry => entry.Pick?.Kind == PickKind.Artist));
        desk.Form.NeverAgain();
        Assert.StartsWith("There is not enough to go on", desk.Form.Status.Text);
    });
}
