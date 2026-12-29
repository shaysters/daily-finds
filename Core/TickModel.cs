namespace DailyFinds;

public sealed record TickItem(string Id, string Name, string Group, IReadOnlyList<string> ParentIds, int Size);

/// <param name="Under">The name of the item it is listed under, if any.</param>
public sealed record TickRow(TickItem Item, int Depth, string? Under);

/// <summary>Genres or countries to tick, under their group and nearest parent.</summary>
public sealed class TickModel
{
    private readonly Dictionary<string, TickItem> byId;
    private readonly Dictionary<string, TickRow[]> rows = [];
    private readonly Dictionary<string, List<string>> below = [];
    private readonly HashSet<string> ticked;

    public static IReadOnlyList<TickItem> Items(GenreCatalogue genres) => [.. genres.All.Select(genre => new TickItem(genre.Id, genre.Name, Words.Place(genre.Family), genre.ParentIds, genre.Size))];
    public static IReadOnlyList<TickItem> Items(CountryCatalogue countries) =>
        [.. countries.All.Select(country => new TickItem(country.Code, Words.Place(country.Name), Words.Place(country.Region), country.Areas == null ? [] : [Country.Whole(country.Code)], country.Size))];

    public static TickModel Of(GenreCatalogue genres, bool all, IReadOnlySet<string> chosen) => new([.. genres.Families.Select(Words.Place)], Items(genres), all, chosen);
    public static TickModel Of(CountryCatalogue countries, bool all, IReadOnlySet<string> chosen) => new([.. countries.Regions.Select(Words.Place)], Items(countries), all, chosen);

    private TickModel(IReadOnlyList<string> groups, IReadOnlyList<TickItem> items, bool all, IReadOnlySet<string> chosen)
    {
        Groups = groups;
        byId = items.ToDictionary(item => item.Id);
        ticked = [.. items.Where(item => all || chosen.Contains(item.Id)).Select(item => item.Id)];
        foreach (string group in groups)
        {
            var members = Members(items, group);
            var above = Above(members);
            foreach (var (child, parent) in above)
            {
                if (!below.TryGetValue(parent, out var list)) below[parent] = list = [];
                list.Add(child);
            }
            var found = new List<TickRow>();
            void Add(TickItem item, int depth)
            {
                found.Add(new(item, depth, above.TryGetValue(item.Id, out string? parent) ? byId[parent].Name : null));
                foreach (string child in below.GetValueOrDefault(item.Id) ?? []) Add(byId[child], depth + 1);
            }
            foreach (var item in members.Where(item => !above.ContainsKey(item.Id))) Add(item, 0);
            rows[group] = [.. found];
        }
    }

    internal static TickItem[] Members(IEnumerable<TickItem> items, string group) =>
        [.. items.Where(item => item.Group == group).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The one parent each member is listed under, in the members' order. Rings in the data are cut open.</summary>
    internal static Dictionary<string, string> Above(IReadOnlyList<TickItem> members)
    {
        var inside = members.Select(item => item.Id).ToHashSet();
        var above = new Dictionary<string, string>();
        foreach (var item in members)
            foreach (string parent in item.ParentIds.Where(inside.Contains))
                if (!Reaches(above, parent, item.Id)) { above[item.Id] = parent; break; }
        return above;
    }

    private static bool Reaches(Dictionary<string, string> above, string from, string target)
    {
        for (string? at = from; at != null; at = above.GetValueOrDefault(at)) if (at == target) return true;
        return false;
    }

    public IReadOnlyList<string> Groups { get; }
    public bool All => ticked.Count == byId.Count;
    public IEnumerable<string> Chosen => ticked;
    public int Count => byId.Count;
    public bool Ticked(string id) => ticked.Contains(id);
    public IReadOnlyList<TickRow> In(string group) => rows[group];

    /// <summary>The whole name first, then names that begin with it, then names that hold it. Inside those, the most music first.</summary>
    public IReadOnlyList<TickRow> Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        string key = Names.Key(text);
        return [.. rows.Values.SelectMany(group => group).Select(row => (Row: row, Key: Names.Key(row.Item.Name))).Where(row => row.Key.Contains(key, StringComparison.Ordinal))
            .OrderBy(row => row.Key == key ? 0 : row.Key.StartsWith(key, StringComparison.Ordinal) ? 1 : 2).ThenByDescending(row => row.Row.Item.Size).Select(row => row.Row)];
    }

    /// <summary>Also sets everything listed under it.</summary>
    public void Set(string id, bool on)
    {
        if (on) ticked.Add(id); else ticked.Remove(id);
        foreach (string child in below.GetValueOrDefault(id) ?? []) Set(child, on);
    }

    public void SetGroup(string group, bool on) { foreach (var row in rows[group]) if (on) ticked.Add(row.Item.Id); else ticked.Remove(row.Item.Id); }
    public void SetAll(bool on) { foreach (string group in Groups) SetGroup(group, on); }

    public string TotalText => ticked.Count == byId.Count ? Words.Of("All {all} ticked", byId.Count) : ticked.Count == 0 ? Words.Of("None of {all} ticked", byId.Count) : Words.Of("{count} of {all} ticked", ticked.Count, byId.Count);
    public string GroupText(string group) => CountText(group, rows[group].Count(row => Ticked(row.Item.Id)), rows[group].Length);
    internal static string CountText(string group, int on, int all) => on == all ? Words.Of("{group}, all of {all}", group, all) : on == 0 ? Words.Of("{group}, none of {all}", group, all) : Words.Of("{group}, {count} of {all}", group, on, all);
}
