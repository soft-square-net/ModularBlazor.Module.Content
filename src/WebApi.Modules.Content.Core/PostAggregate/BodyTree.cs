using soft.square.net.WebApi.Modules.Content.Core;
namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A post's body tree (DynamicFields' displays design, "The body tree"): one <c>block.body</c> holding blocks and
/// <c>block.section</c>s, which may hold blocks and sections. In Content every node of the tree is a content of the post
/// (made for it, or shared from the library); a container's content holds only its own values, and what sits in it is
/// the post's contents whose <see cref="PostContent.ParentId"/> names it.
/// </summary>
public static class BodyTree
{
    /// <summary>The post's body.</summary>
    public const string Body = "block.body";

    /// <summary>A titled part of the body.</summary>
    public const string Section = "block.section";

    /// <summary>The paragraph block the migration turns the old body text into.</summary>
    public const string Paragraph = "block.paragraph";

    /// <summary>The value of a paragraph that holds its text.</summary>
    public const string ParagraphTextKey = "text";

    /// <summary>
    /// Whether contents may sit in a content of this field: the body and sections, and a tenant's own copies of them,
    /// keyed under them (<c>block.body.long</c>, <c>block.section-faq</c>).
    /// </summary>
    public static bool IsContainer(string? fieldKey) =>
        fieldKey is { Length: > 0 } key && (IsUnder(key, Body) || IsUnder(key, Section));

    /// <summary>Whether a content of this field is a body (the starter one or a copy).</summary>
    public static bool IsBody(string? fieldKey) => fieldKey is { Length: > 0 } key && IsUnder(key, Body);

    private static bool IsUnder(string key, string container) =>
        key == container || (key.Length > container.Length && key.StartsWith(container, StringComparison.Ordinal)
                             && key[container.Length] is '.' or '-');

    /// <summary>
    /// Checks a post's contents as a tree, in reading order: a parent is listed before what it holds, is placed (not in
    /// the tray) and is a container (<paramref name="isContainer"/>, by content id); a content in the tray sits in nothing.
    /// </summary>
    public static void Validate(IReadOnlyList<ContentRef> contents, Func<Guid, bool> isContainer)
    {
        var seen = new Dictionary<Guid, ContentRef>();
        var depth = new Dictionary<Guid, int>();
        foreach (var content in contents)
        {
            if (content.InTray && content.Parent is not null)
                throw new DomainException(Texts.T("A content in the post's tray sits in no body or section."));
            if (content.Parent is { } parent)
            {
                if (!seen.TryGetValue(parent, out var holder))
                    throw new DomainException(Texts.T("A content's body or section must be one of the post's contents, listed before it."));
                if (holder.InTray) throw new DomainException(Texts.T("A content in the post's tray holds nothing."));
                if (!isContainer(parent)) throw new DomainException(Texts.T("Only a body or a section holds other contents."));
                depth[content.ContentId] = depth[parent] + 1;
                if (depth[content.ContentId] > MaxDepth)
                    throw new DomainException(Texts.T("Body nesting cannot exceed {0} levels.", MaxDepth));
            }
            else depth[content.ContentId] = 1;
            seen[content.ContentId] = content;
        }
    }

    /// <summary>The deepest a content sits in a post (the document's own limit).</summary>
    public const int MaxDepth = 12;
}
