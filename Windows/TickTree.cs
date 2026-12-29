namespace DailyFinds;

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

    internal static TickTree Of(GenreCatalogue genres, bool all, IReadOnlySet<string> chosen) => new(Words.Of("Genres"), Words.Of("Find a genre"), Words.Of("&Find a genre, then press Enter:"), [.. genres.Families.Select(Words.Place)],
        TickModel.Items(genres), text => genres.Find(text)?.Id, all, chosen);

    internal static TickTree Of(CountryCatalogue countries, bool all, IReadOnlySet<string> chosen) => new(Words.Of("Countries"), Words.Of("Find a country"), Words.Of("&Find a country, then press Enter:"), [.. countries.Regions.Select(Words.Place)],
        TickModel.Items(countries),
        text => countries.All.FirstOrDefault(country => Names.Key(country.Name) == Names.Key(text) || Names.Key(Words.Place(country.Name)) == Names.Key(text))?.Code, all, chosen);

    private TickTree(string name, string finding, string how, IReadOnlyList<string> groups, IReadOnlyList<TickItem> items, Func<string, string?> find, bool all, IReadOnlySet<string> chosen)
    {
        this.items = items;
        this.find = find;
        Tree.AccessibleName = name;
        Search.AccessibleName = finding;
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
        var above = Ui.Row(Ui.Label(how), Search,
            Ui.Button(Words.Of("Tick &all"), () => SetAll(true)), Ui.Button(Words.Of("Tick &none"), () => SetAll(false)));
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
            var members = TickModel.Members(items, family);
            var above = TickModel.Above(members);
            var root = new TreeNode(family) { Name = family };
            foreach (var genre in members) nodes[genre.Id] = new(genre.Name) { Tag = genre };
            foreach (var genre in members) (above.TryGetValue(genre.Id, out string? parent) ? nodes[parent] : root).Nodes.Add(nodes[genre.Id]);
            Tree.Nodes.Add(root);
        }
        Tree.EndUpdate();
        if (Tree.Nodes.Count > 0) Tree.SelectedNode = Tree.Nodes[0];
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
        family.Text = TickModel.CountText(family.Name, on, below.Length);
        working = before;
    }

    private static IEnumerable<TreeNode> Below(TreeNode node) => node.Nodes.Cast<TreeNode>().SelectMany(child => Below(child).Prepend(child));
}
