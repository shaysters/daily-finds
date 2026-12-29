namespace DailyFinds;

/// <summary>What the user asked never to see again, going only as far as they chose each time.</summary>
public sealed class BlockRules
{
    private readonly Block[] blocks;
    private readonly HashSet<string> genres = [];
    private readonly HashSet<string> listed = [];

    public BlockRules(IEnumerable<Block> blocks, GenreCatalogue catalogue)
    {
        this.blocks = [.. blocks];
        foreach (var block in this.blocks.Where(block => block.Target == BlockTarget.Genre))
        {
            IEnumerable<string> reach = block.Wider ? catalogue.WithSubgenres(block.Id) : [block.Id];
            genres.UnionWith(reach);
            if (block.ListedUnder) listed.UnionWith(reach);
        }
    }

    public bool GenreBlocked(string genreId) => genres.Contains(genreId);

    /// <param name="name">Title and artist, because one song can have several recordings.</param>
    /// <param name="artistIds">The main artist first.</param>
    /// <param name="mainArtist">Their name, which is all that is known about artists of free music.</param>
    public bool Blocked(PickKind kind, string id, string name, IReadOnlyList<string> artistIds, IReadOnlyList<string> tagGenreIds, string? mainArtist = null) =>
        tagGenreIds.Any(listed.Contains) || blocks.Any(block => block.Target switch
        {
            BlockTarget.Song => kind == PickKind.Song && (block.Id == id || Names.SameWork(block.Name, name)),
            BlockTarget.Album => kind == PickKind.Album && (block.Id == id || Names.SameWork(block.Name, name)),
            BlockTarget.Artist => (block.Wider ? artistIds.Contains(block.Id) : artistIds.FirstOrDefault() == block.Id)
                || artistIds.FirstOrDefault()?.StartsWith(FreeMusic.Start, StringComparison.Ordinal) == true && artistIds[0] == FreeMusic.Artist(block.Name)
                || mainArtist != null && block.Id == FreeMusic.Artist(mainArtist),
            _ => false
        });
}
