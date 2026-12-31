namespace DailyFinds;

public class GenreCatalogueTests
{
    private static readonly GenreCatalogue Shipped = GenreCatalogue.Load();

    [Fact]
    public void ShippedListIsWhole()
    {
        Assert.True(Shipped.All.Count >= 2900);
        foreach (string name in new[] { "protest song", "ukrainian rock", "mongolian throat singing", "chinese hip hop" }) Assert.NotNull(Shipped.Find(name));
        foreach (var (name, family) in new[] { ("volksmusik", "European folk"), ("bollywood", "South Asian"), ("deutschrock", "Rock"), ("glitchcore", "Electronic"), ("tuareg", "African"), ("sevdah", "European folk") })
            Assert.Equal(family, Shipped.Find(name)?.Family);
        // Picks are random, so nobody should be given music made for hate.
        foreach (string name in new[] { "rock against communism", "national socialist black metal", "rechtsrock", "white power", "hatecore" }) Assert.Null(Shipped.Find(name));
        Assert.Equal(Shipped.All.Count, Shipped.All.Select(genre => genre.Id).Distinct().Count());
        Assert.All(Shipped.All, genre => Assert.All(genre.ParentIds, parent => Assert.NotNull(Shipped.Find(parent))));
        Assert.All(Shipped.All, genre => Assert.Contains(genre.Family, Shipped.Families));
        Assert.All(Shipped.All, genre => Assert.Same(genre, Shipped.Find(genre.Name)));
    }

    [Fact]
    public void FewGenresHaveNoFamily() =>
        Assert.True(Shipped.All.Count(genre => genre.Family == "Other genres") <= Shipped.All.Count * 0.05);

    [Fact]
    public void MostGenresHaveMusic() =>
        Assert.True(Shipped.All.Count(genre => genre.Size > 0) >= Shipped.All.Count * 0.5);

    [Theory]
    [InlineData("samba", "Brazilian")]
    [InlineData("gamelan", "Southeast Asian")]
    [InlineData("dungeon synth", "Electronic")]
    [InlineData("dream pop", "Rock")]
    [InlineData("free jazz", "Jazz")]
    [InlineData("Hip-Hop", "Hip hop")]
    [InlineData("forro", "Brazilian")]
    public void GenresSitInASensibleFamily(string name, string family) => Assert.Equal(family, Shipped.Find(name)!.Family);

    [Fact]
    public void SubgenresAreFoundEvenWhenLinksLoop()
    {
        var list = new GenreCatalogue([
            new("a", "a", "X", ["c"], 1, null), new("b", "b", "X", ["a"], 1, null),
            new("c", "c", "X", ["b"], 1, null), new("d", "d", "X", [], 1, null)]);
        Assert.Equal(["a", "b", "c"], list.WithSubgenres("a").Order());
        Assert.Equal(["d"], list.WithSubgenres("d"));
    }
}
