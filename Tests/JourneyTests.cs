namespace DailyFinds;

public sealed class JourneyTests : IDisposable
{
    private static readonly GenreCatalogue Genres = new([new("g1", "dream pop", "Rock", [], 1, null), new("g2", "punk", "Rock", [], 1, null), new("g3", "samba", "Brazilian", [], 1, null)]);
    private static readonly DateOnly Today = new(2026, 12, 27);
    private readonly TempFolder folder = new();
    private readonly Library library;
    public JourneyTests() => library = new(folder.Path);
    public void Dispose() => folder.Dispose();

    [Fact]
    public void ItStartsEmpty() => Assert.Contains("first picks", Journey.Text(library, Genres, Today));

    [Fact]
    public void EverythingGivenIsCounted()
    {
        library.AddDay(Sample.Day("2026-12-26", Sample.Pick(id: "1", title: "One", artist: "A", year: 1991) with { CountryCode = "SY", CountryName = "Syria" },
            Sample.Pick(PickKind.Artist, "2", "B", "B", year: 1950, genre: "g3", genreName: "samba") with { CountryCode = "GH", CountryName = "Ghana" }) with
            { OnThisDay = Sample.Pick(PickKind.Album, "3", "Old", "C", year: 1949, genre: "", genreName: ""), OnThisDayDone = true });
        library.AddDay(Sample.Day("2026-12-27", Sample.Pick(id: "4", title: "Two", artist: "A", artistIds: ["artist-1"], year: 1994, genre: "g2", genreName: "punk") with { CountryCode = "GH", CountryName = "Ghana" }));
        library.AddDay(Sample.Day("2026-12-28", Sample.Pick(id: "5", year: 2020)));
        library.SaveFinds([new(Sample.Pick(), Today, ""), new(Sample.Pick(id: "9"), Today, "", "Sam")]);
        string[] lines = Journey.Text(library, Genres, Today).Split("\r\n");
        Assert.StartsWith("Discoveries: 4. Days: 2. The first was on ", lines[0]);
        foreach (string line in new[] { "Songs: 2. Artists: 1. Albums: 1, with 1 from On this day.", "Different artists: 3.", "Countries: 2, counting only picks that were found through their country.",
            "Genres: 3. Genre families: 2.", "Decades: 2.", "Saved to Finds: 2, with 1 from friends.", "Ghana: 2", "Syria: 1", "Before 1950: 1", "1990s: 2", "Rock: 2", "dream pop: 1" }) Assert.Contains(line, lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("2020s"));
        Assert.Single(lines, line => line.StartsWith("Ghana, on ") && line.EndsWith("with B"));
        Assert.Single(lines, line => line.StartsWith("Syria, on ") && line.EndsWith("with One by A"));
    }
}
