namespace DailyFinds;

internal sealed record TickItem(string Id, string Name, string Group, IReadOnlyList<string> ParentIds, int Size);

/// <summary>Takes Enter and Down for itself. Otherwise Enter would press the window's OK button.</summary>
internal sealed class SearchBox : TextBox
{
    internal event Action? Entered;

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key is not (Keys.Enter or Keys.Down)) return base.ProcessCmdKey(ref message, key);
        Entered?.Invoke();
        return true;
    }
}

/// <summary>Items under their group and nearest parent, with a box to tick for each. Used for genres and countries.</summary>
internal sealed class TickTree : UserControl
{
    private readonly Dictionary<string, TreeNode> nodes = [];
    private readonly IReadOnlyList<TickItem> items;
    private readonly Func<string, string?> find;
    private bool working;

    internal SearchBox Search { get; } = new() { Width = 320 };
    internal TreeView Tree { get; } = new() { CheckBoxes = true, HideSelection = false };

    internal static TickTree Of(GenreCatalogue genres, bool all, IReadOnlySet<string> chosen) => new("Genres", "genre", genres.Families,
        [.. genres.All.Select(genre => new TickItem(genre.Id, genre.Name, genre.Family, genre.ParentIds, genre.Size))], text => genres.Find(text)?.Id, all, chosen);

    internal static TickTree Of(CountryCatalogue countries, bool all, IReadOnlySet<string> chosen) => new("Countries", "country", countries.Regions,
        [.. countries.All.Select(country => new TickItem(country.Code, country.Name, country.Region, country.Areas == null ? [] : [Country.Whole(country.Code)], country.Size))],
        text => countries.All.FirstOrDefault(country => Names.Key(country.Name) == Names.Key(text))?.Code, all, chosen);

    private TickTree(string name, string one, IReadOnlyList<string> groups, IReadOnlyList<TickItem> items, Func<string, string?> find, bool all, IReadOnlySet<string> chosen)
    {
        this.items = items;
        this.find = find;
        Tree.AccessibleName = name;
        Search.AccessibleName = "Find a " + one;
        AccessibleName = ""; // Otherwise Windows gives it the text of the label before it.
        Dock = DockStyle.Fill;
        Build(groups);
        working = true;
        foreach (var (id, node) in nodes) node.Checked = all || chosen.Contains(id);
        working = false;
        foreach (TreeNode family in Tree.Nodes) Recount(family);
        Tree.AfterCheck += (_, change) => Ticked(change.Node!);
        Search.Entered += () =>
        {
            if (Find(Search.Text)) Tree.Focus();
            else System.Media.SystemSounds.Beep.Play();
        };
        var above = Ui.Row(Ui.Label($"&Find a {one}, then press Enter:"), Search,
            Ui.Button("Tick &all", () => SetAll(true)), Ui.Button("Tick &none", () => SetAll(false)));
        Controls.Add(Ui.Stack(Tree, above, Tree));
    }

    internal bool All => nodes.Values.All(node => node.Checked);
    internal IEnumerable<string> Chosen => nodes.Where(pair => pair.Value.Checked).Select(pair => pair.Key);
    internal TreeNode? Node(string name) => find(name) is { } id ? nodes.GetValueOrDefault(id) : null;

    private void Build(IReadOnlyList<string> groups)
    {
        Tree.BeginUpdate();
        foreach (string family in groups)
        {
            var members = items.Where(item => item.Group == family).OrderBy(genre => genre.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var inside = members.Select(genre => genre.Id).ToHashSet();
            var above = new Dictionary<string, string>();
            foreach (var genre in members)
                foreach (string parent in genre.ParentIds.Where(inside.Contains))
                    if (!Reaches(above, parent, genre.Id)) { above[genre.Id] = parent; break; }
            var root = new TreeNode(family) { Name = family };
            foreach (var genre in members) nodes[genre.Id] = new(genre.Name) { Tag = genre };
            foreach (var genre in members) (above.TryGetValue(genre.Id, out string? parent) ? nodes[parent] : root).Nodes.Add(nodes[genre.Id]);
            Tree.Nodes.Add(root);
        }
        Tree.EndUpdate();
        if (Tree.Nodes.Count > 0) Tree.SelectedNode = Tree.Nodes[0];
    }

    private static bool Reaches(Dictionary<string, string> above, string from, string target)
    {
        for (string? at = from; at != null; at = above.GetValueOrDefault(at)) if (at == target) return true;
        return false;
    }

    internal bool Find(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string key = Names.Key(text);
        string? id = find(text)
            ?? items.Where(item => Names.Key(item.Name).StartsWith(key, StringComparison.Ordinal)).MaxBy(item => item.Size)?.Id
            ?? items.Where(item => Names.Key(item.Name).Contains(key, StringComparison.Ordinal)).MaxBy(item => item.Size)?.Id;
        if (id == null) return false;
        Tree.SelectedNode = nodes[id];
        nodes[id].EnsureVisible();
        return true;
    }

    private void Ticked(TreeNode node)
    {
        if (working) return;
        working = true;
        Tree.BeginUpdate();
        SetBelow(node, node.Checked);
        var family = node;
        while (family.Parent != null) family = family.Parent;
        Recount(family);
        Tree.EndUpdate();
        working = false;
    }

    private static void SetBelow(TreeNode node, bool on)
    {
        foreach (TreeNode child in node.Nodes) { child.Checked = on; SetBelow(child, on); }
    }

    private void SetAll(bool on)
    {
        working = true;
        Tree.BeginUpdate();
        foreach (var node in nodes.Values) node.Checked = on;
        foreach (TreeNode family in Tree.Nodes) Recount(family);
        Tree.EndUpdate();
        working = false;
    }

    private void Recount(TreeNode family)
    {
        var below = Below(family).ToArray();
        int on = below.Count(node => node.Checked);
        bool before = working;
        working = true;
        family.Checked = on == below.Length;
        family.Text = $"{family.Name}, {(on == below.Length ? "all" : on == 0 ? "none" : on)} of {below.Length}";
        working = before;
    }

    private static IEnumerable<TreeNode> Below(TreeNode node) => node.Nodes.Cast<TreeNode>().SelectMany(child => Below(child).Prepend(child));
}
