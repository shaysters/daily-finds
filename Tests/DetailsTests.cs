namespace DailyFinds;

/// <summary>The row already says the genre, country and year. The details only add what is new.</summary>
public class DetailsTests
{
    private static Pick Extasy(string reason) => Sample.Pick(artist: "Extasy", genre: "", genreName: "") with { CountryCode = "SK", CountryName = "Slovakia", Reason = reason, Explicitness = Explicitness.No };
    private static ArtistAbout About(string? type = "Group", string? from = "Slovakia", int? began = null, string? text = null) => new("a", type, from, began, null, text, default);

    [Fact]
    public void NothingIsSaidTwice()
    {
        var pick = Extasy("Local music from Slovakia, with few known listeners. No genre is listed.");
        Assert.Equal("A local artist with few known listeners.", ShareText.Details(pick));
        Assert.Null(About().Line(pick));
        Assert.Equal("About Extasy: Group, active since 1991.", About(began: 1991).Line(pick));
        Assert.Equal("About Extasy: Slovak dance group.", About(text: "Slovak dance group.").Line(pick));
        Assert.Equal("About Extasy: Group from Bratislava.", About(from: "Bratislava").Line(pick));
    }

    [Theory]
    [InlineData("From Slovakia. No genre is listed.", "")]
    [InlineData("From Slovakia. Titled in one of the country's own languages.", "")]
    [InlineData("From dream pop, drawn from every genre.", "")]
    [InlineData("From dream pop, one of your genres, in your hidden gems range.", "")]
    [InlineData("From dream pop, one of your genres. Nothing fit your hidden gems setting here, so this may not match it.", "Nothing fit your hidden gems setting here, so this may not match it.")]
    [InlineData("A US chart hit from 1991, in dream pop.", "A US chart hit from 1991.")]
    [InlineData("From Slovakia. A surprise day: dream pop is not one of your chosen genres.", "A surprise day: dream pop is not one of your chosen genres.")]
    public void PicksFromBeforeAreTidiedToo(string stored, string shown) =>
        Assert.Equal(shown, ShareText.Details(Sample.Pick() with { CountryName = "Slovakia", Reason = stored }));

    [Fact]
    public void OnlyAnExplicitLabelIsWorthSaying()
    {
        Assert.Contains("Labelled explicit.", ShareText.Details(Extasy("") with { Explicitness = Explicitness.Yes }));
        Assert.Equal("", ShareText.Details(Extasy("")));
    }

    [Fact]
    public void AnArtistRowThatSaysSinceWhenIsNotRepeated()
    {
        var pick = Extasy("") with { Kind = PickKind.Artist, Year = 1991 };
        Assert.Null(About(began: 1991).Line(pick));
        Assert.Equal("About Extasy: Artist, born in 1991.", About("Person", began: 1991).Line(pick));
    }

    [Fact]
    public void EmptyDetailsSaySoInFewWords()
    {
        Assert.Equal("Nothing more is known about this one.", PickLists.Whole("", null));
        Assert.Equal("About X: Group.", PickLists.Whole("", "About X: Group."));
        Assert.Equal("One.\r\nTwo.", PickLists.Whole("One.", "Two."));
    }

    [Fact]
    public void AFriendsNameIsOnlySaidOnce()
    {
        using var folder = new TempFolder();
        var library = new Library(folder.Path);
        library.SaveFinds([new(Sample.Pick() with { Reason = "From Andre." }, new(2026, 12, 28), "", "Andre")]);
        var row = Assert.Single(new PickLists(library).Finds("", null, ""));
        Assert.Contains("from Andre", row.Text);
        Assert.DoesNotContain("Andre", row.Details);
    }
}
