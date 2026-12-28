namespace DailyFinds;

public class BlockRulesTests
{
    private static readonly GenreCatalogue Genres = new([
        new("metal", "metal", "Metal", [], 100, null), new("doom", "doom metal", "Metal", ["metal"], 100, null), new("jazz", "jazz", "Jazz", [], 100, null)]);

    private static bool Song(Block block, string id = "s1", string name = "Song by A", string[]? artists = null, string[]? tags = null) =>
        new BlockRules([block], Genres).Blocked(PickKind.Song, id, name, artists ?? ["a"], tags ?? []);

    [Fact]
    public void ASongBlockLeavesTheArtist()
    {
        var block = new Block(BlockTarget.Song, "s1", "Song by A");
        Assert.True(Song(block));
        Assert.True(Song(block, "another-recording", "SONG by a"));
        Assert.False(Song(block, "s2", "Other by A"));
        Assert.False(new BlockRules([block], Genres).Blocked(PickKind.Album, "s1", "Song by A", ["a"], []));
    }

    [Fact]
    public void AnArtistBlockLeavesCollaborationsUnlessAsked()
    {
        Assert.True(Song(new(BlockTarget.Artist, "a", "A"), artists: ["a"]));
        Assert.True(Song(new(BlockTarget.Artist, "a", "A"), artists: ["a", "b"]));
        Assert.False(Song(new(BlockTarget.Artist, "b", "B"), artists: ["a", "b"]));
        Assert.True(Song(new(BlockTarget.Artist, "b", "B", Wider: true), artists: ["a", "b"]));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AGenreBlockLeavesSubgenresUnlessAsked(bool wider, bool blocked)
    {
        var rules = new BlockRules([new(BlockTarget.Genre, "metal", "metal", wider)], Genres);
        Assert.True(rules.GenreBlocked("metal"));
        Assert.Equal(blocked, rules.GenreBlocked("doom"));
        Assert.False(rules.GenreBlocked("jazz"));
    }

    [Theory]
    [InlineData(false, false, "metal", false)]
    [InlineData(false, true, "metal", true)]
    [InlineData(false, true, "doom", false)]
    [InlineData(true, false, "doom", false)]
    [InlineData(true, true, "doom", true)]
    public void MusicFromOtherGenresStaysUnlessAsked(bool wider, bool listed, string tag, bool blocked) =>
        Assert.Equal(blocked, Song(new(BlockTarget.Genre, "metal", "metal", wider, listed), tags: ["jazz", tag]));
}
