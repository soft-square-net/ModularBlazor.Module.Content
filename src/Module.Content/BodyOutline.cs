namespace soft.square.net.Module.Content;

/// <summary>
/// The post page's body outline: the post's contents as a tree (a body holding blocks and sections, a section holding
/// blocks and sections) and its tray (contents used by the post but not placed). Moves return the post's whole content
/// list in reading order (a parent before what it holds, the tray last), as <c>PUT /posts/{id}/contents</c> takes it.
/// Plain functions (no Blazor, no HTTP), so the unit tests compile this file.
/// </summary>
public static class BodyOutline
{
    /// <summary>One content of the post: its id, field, required flag, container (null: the top) and whether it is in the tray.</summary>
    public sealed record Item(Guid Id, string FieldKey, bool Required, Guid? Parent, bool InTray);

    /// <summary>A node of the outline: a content and what it holds.</summary>
    public sealed record Node(Item Item, IReadOnlyList<Node> Children)
    {
        public bool IsContainer => BodyOutline.IsContainer(Item.FieldKey);
    }

    /// <summary>A body or a section (or a tenant's copy keyed under them) holds other contents.</summary>
    public static bool IsContainer(string? fieldKey) =>
        fieldKey is { Length: > 0 } key && (Under(key, "block.body") || Under(key, "block.section"));

    private static bool Under(string key, string container) =>
        key == container || (key.Length > container.Length && key.StartsWith(container, StringComparison.Ordinal) && key[container.Length] is '.' or '-');

    /// <summary>The placed contents as a tree, in order.</summary>
    public static IReadOnlyList<Node> Tree(IReadOnlyList<Item> items)
    {
        var placed = items.Where(i => !i.InTray).ToList();
        var ids = placed.Select(i => i.Id).ToHashSet();
        List<Node> Level(Guid? parent, int depth) => depth > 12 ? [] :
            [.. placed.Where(i => i.Parent == parent || (parent is null && i.Parent is { } p && !ids.Contains(p)))
                .Select(i => new Node(i, Level(i.Id, depth + 1)))];
        return Level(null, 1);
    }

    /// <summary>The tray, in order.</summary>
    public static IReadOnlyList<Item> Tray(IReadOnlyList<Item> items) => [.. items.Where(i => i.InTray)];

    /// <summary>The post's body at its top (the first one), where new and placed contents go by default.</summary>
    public static Item? Body(IReadOnlyList<Item> items) =>
        items.FirstOrDefault(i => !i.InTray && i.Parent is null && Under(i.FieldKey, "block.body"));

    /// <summary>The containers new contents can go in, in order, with their depth (1: the top).</summary>
    public static IReadOnlyList<(Item Item, int Depth)> Containers(IReadOnlyList<Item> items)
    {
        var found = new List<(Item, int)>();
        void Walk(IEnumerable<Node> level, int depth)
        {
            foreach (var node in level)
            {
                if (node.IsContainer) found.Add((node.Item, depth));
                Walk(node.Children, depth + 1);
            }
        }
        Walk(Tree(items), 1);
        return found;
    }

    /// <summary>One place up among its siblings (unchanged at the first).</summary>
    public static IReadOnlyList<Item> MoveUp(IReadOnlyList<Item> items, Guid id) => Shift(items, id, -1);

    /// <summary>One place down among its siblings (unchanged at the last).</summary>
    public static IReadOnlyList<Item> MoveDown(IReadOnlyList<Item> items, Guid id) => Shift(items, id, +1);

    /// <summary>Into the container just before it (at its end); unchanged when the one before is not a container.</summary>
    public static IReadOnlyList<Item> Indent(IReadOnlyList<Item> items, Guid id)
    {
        var tree = Mutable(items);
        var (siblings, index) = Find(tree.Roots, id);
        if (siblings is null || index == 0 || !IsContainer(siblings[index - 1].Item.FieldKey)) return items;
        var node = siblings[index];
        siblings.RemoveAt(index);
        siblings[index - 1].Children.Add(node);
        return tree.Flatten();
    }

    /// <summary>Out of its container, right after it; unchanged at the top.</summary>
    public static IReadOnlyList<Item> Outdent(IReadOnlyList<Item> items, Guid id)
    {
        var tree = Mutable(items);
        var (siblings, index) = Find(tree.Roots, id);
        if (siblings is null) return items;
        var parent = FindParent(tree.Roots, id);
        if (parent is null) return items;
        var (outer, at) = Find(tree.Roots, parent.Item.Id);
        var node = siblings[index];
        siblings.RemoveAt(index);
        outer!.Insert(at + 1, node);
        return tree.Flatten();
    }

    /// <summary>
    /// To the tray (not deleted: still used by the post, left out of its documents). What it holds stays in the body: it
    /// takes its place.
    /// </summary>
    public static IReadOnlyList<Item> ToTray(IReadOnlyList<Item> items, Guid id)
    {
        var tree = Mutable(items);
        var (siblings, index) = Find(tree.Roots, id);
        if (siblings is null) return items;
        var node = siblings[index];
        siblings.RemoveAt(index);
        siblings.InsertRange(index, node.Children);
        node.Children.Clear();
        tree.Tray.Add(node.Item);
        return tree.Flatten();
    }

    /// <summary>From the tray to the end of <paramref name="container"/> (the body when null, else the top).</summary>
    public static IReadOnlyList<Item> Place(IReadOnlyList<Item> items, Guid id, Guid? container = null)
    {
        var tree = Mutable(items);
        var item = tree.Tray.FirstOrDefault(i => i.Id == id);
        if (item is null) return items;
        tree.Tray.Remove(item);
        var target = container ?? Body(items)?.Id;
        var node = new MutableNode(item);
        if (target is { } t && FindNode(tree.Roots, t) is { } holder && IsContainer(holder.Item.FieldKey)) holder.Children.Add(node);
        else tree.Roots.Add(node);
        return tree.Flatten();
    }

    private static IReadOnlyList<Item> Shift(IReadOnlyList<Item> items, Guid id, int by)
    {
        var tree = Mutable(items);
        var (siblings, index) = Find(tree.Roots, id);
        if (siblings is null || index + by < 0 || index + by >= siblings.Count) return items;
        (siblings[index], siblings[index + by]) = (siblings[index + by], siblings[index]);
        return tree.Flatten();
    }

    private sealed class MutableNode(Item item)
    {
        public Item Item { get; } = item;
        public List<MutableNode> Children { get; } = [];
    }

    private sealed class MutableTree
    {
        public List<MutableNode> Roots { get; } = [];
        public List<Item> Tray { get; } = [];

        public IReadOnlyList<Item> Flatten()
        {
            var flat = new List<Item>();
            void Walk(IEnumerable<MutableNode> level, Guid? parent)
            {
                foreach (var node in level)
                {
                    flat.Add(node.Item with { Parent = parent, InTray = false });
                    Walk(node.Children, node.Item.Id);
                }
            }
            Walk(Roots, null);
            flat.AddRange(Tray.Select(i => i with { Parent = null, InTray = true }));
            return flat;
        }
    }

    private static MutableTree Mutable(IReadOnlyList<Item> items)
    {
        var tree = new MutableTree();
        void Add(IEnumerable<Node> level, List<MutableNode> into)
        {
            foreach (var node in level)
            {
                var copy = new MutableNode(node.Item);
                into.Add(copy);
                Add(node.Children, copy.Children);
            }
        }
        Add(Tree(items), tree.Roots);
        tree.Tray.AddRange(Tray(items));
        return tree;
    }

    private static (List<MutableNode>? Siblings, int Index) Find(List<MutableNode> level, Guid id)
    {
        var index = level.FindIndex(n => n.Item.Id == id);
        if (index >= 0) return (level, index);
        foreach (var node in level)
            if (Find(node.Children, id) is { Siblings: not null } found) return found;
        return (null, -1);
    }

    private static MutableNode? FindNode(List<MutableNode> level, Guid id)
    {
        foreach (var node in level)
        {
            if (node.Item.Id == id) return node;
            if (FindNode(node.Children, id) is { } found) return found;
        }
        return null;
    }

    private static MutableNode? FindParent(List<MutableNode> level, Guid id)
    {
        foreach (var node in level)
        {
            if (node.Children.Any(c => c.Item.Id == id)) return node;
            if (FindParent(node.Children, id) is { } found) return found;
        }
        return null;
    }
}
