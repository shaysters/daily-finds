using System.Text.Json;

namespace DailyFinds;

/// <summary>Size is how much music the genre had when the list was made, up to 1,000.</summary>
public sealed record Genre(string Id, string Name, string Family, IReadOnlyList<string> ParentIds, int Size, string? WikiTitle);

public sealed class GenreCatalogue
{
    private readonly Dictionary<string, Genre> byId;
    private readonly Dictionary<string, Genre> byName;
    private readonly Dictionary<string, Genre> byKey = [];
    private readonly ILookup<string, Genre> children;

    public GenreCatalogue(IEnumerable<Genre> genres)
    {
        All = [.. genres];
        byId = All.ToDictionary(genre => genre.Id);
        byName = All.ToDictionary(genre => genre.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var genre in All) byKey.TryAdd(Names.Key(genre.Name), genre);
        children = All.SelectMany(genre => genre.ParentIds.Select(parent => (parent, genre))).ToLookup(pair => pair.parent, pair => pair.genre);
        Families = [.. All.Select(genre => genre.Family).Distinct().OrderBy(family => family == "Other genres").ThenBy(family => family, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static GenreCatalogue Load()
    {
        using var file = typeof(GenreCatalogue).Assembly.GetManifestResourceStream("DailyFinds.Genres.json")!;
        return new(JsonSerializer.Deserialize<Genre[]>(file)!);
    }

    public IReadOnlyList<Genre> All { get; }
    public IReadOnlyList<string> Families { get; }

    public Genre? Find(string idOrName) => byId.GetValueOrDefault(idOrName) ?? byName.GetValueOrDefault(idOrName) ?? byKey.GetValueOrDefault(Names.Key(idOrName));

    public IReadOnlySet<string> WithSubgenres(string id)
    {
        var found = new HashSet<string> { id };
        var waiting = new Queue<string>(found);
        while (waiting.TryDequeue(out var next))
            foreach (var child in children[next])
                if (found.Add(child.Id)) waiting.Enqueue(child.Id);
        return found;
    }
}
