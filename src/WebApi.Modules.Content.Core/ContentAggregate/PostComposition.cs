using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;

/// <summary>
/// How a post's document is put together from its root values and its contents (pure functions; the application layer
/// loads what they need). The node ids of the contents must be unique within the post: they key its translations.
/// </summary>
public static class PostComposition
{
    /// <summary>The working document: the root, then each content's current values, in order (all at the top).</summary>
    public static PostDocument Working(PostDocument root, IEnumerable<Guid> order, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        Working(root, order.Select(id => new ContentRef(id)), contents);

    /// <summary>
    /// The working document: the root, then the post's contents at their current values as a tree (each in its body or
    /// section, in order); the tray's contents are left out.
    /// </summary>
    public static PostDocument Working(PostDocument root, IEnumerable<ContentRef> refs, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        Assemble(root, refs, id => contents.TryGetValue(id, out var content)
            ? content.Node
            : throw new DomainException(Texts.T("Content {0} was not found.", id)));

    /// <summary>
    /// What a publication pins: every content that has an accepted revision, at that revision. The post checks that its
    /// required contents are all there.
    /// </summary>
    public static IReadOnlyDictionary<Guid, int> AcceptedPins(IEnumerable<PostContent> refs, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        refs.Where(r => !r.InTray && contents.TryGetValue(r.ContentId, out var c) && c.AcceptedRevision is not null)
            .ToDictionary(r => r.ContentId, r => contents[r.ContentId].AcceptedRevision!.Value);

    /// <summary>
    /// The published document: the root, then each pinned content at its pinned revision, as a tree in order (unpinned
    /// ones, and what sits in them, left out; the tray too).
    /// </summary>
    public static PostDocument Published(PostDocument root, IEnumerable<PostContent> refs, IReadOnlyDictionary<Guid, int> pins,
        Func<Guid, int, PostNode> revision) =>
        Assemble(root, refs.OrderBy(r => r.Order).Select(r => r.ToRef()),
            id => pins.TryGetValue(id, out var pin) ? revision(id, pin) : null);

    /// <summary>Requires that the contents' node ids are unique within one post.</summary>
    public static void RequireUniqueNodes(IEnumerable<ContentItem> contents)
    {
        var duplicate = contents.GroupBy(c => c.NodeId, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new DomainException(Texts.T("Two contents of the Post have the node id '{0}'.", duplicate.Key));
    }

    /// <summary>
    /// The root with the placed contents as a tree: a content's node keeps its own children, followed by the contents that
    /// sit in it. A content without a node (<paramref name="node"/> null: not pinned) is left out with what it holds.
    /// </summary>
    private static PostDocument Assemble(PostDocument root, IEnumerable<ContentRef> refs, Func<Guid, PostNode?> node)
    {
        var placed = refs.Where(r => !r.InTray).ToList();
        var held = placed.Where(r => r.Parent is not null).ToLookup(r => r.Parent!.Value);
        List<PostNode> Build(IEnumerable<ContentRef> level, int depth) =>
            depth > BodyTree.MaxDepth ? [] :
            [.. level.Select(r => (Ref: r, Node: node(r.ContentId))).Where(x => x.Node is not null)
                .Select(x => held.Contains(x.Ref.ContentId)
                    ? x.Node! with { Children = [.. x.Node!.Children ?? [], .. Build(held[x.Ref.ContentId], depth + 1)] }
                    : x.Node!)];
        return root with { Children = Build(placed.Where(r => r.Parent is null), 1) };
    }
}
