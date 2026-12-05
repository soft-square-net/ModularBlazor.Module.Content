using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Content.Core.Revisions;

// The structured diff between two revisions (of a shared content, or of a post's document), by node id and value. It is
// an API contract: ContentDesigner's diff window (R3) renders it as it is, so the names below are its schema names and
// keep their meaning. Every list is in reading order of the newer side ("to"); a removed node is placed where it was.

/// <summary>What changed between two revisions of a content or a post (see <see cref="RevisionDiffer"/>).</summary>
/// <param name="Subject"><c>content</c> or <c>post</c>.</param>
/// <param name="SubjectId">The content's id, or the post's id.</param>
/// <param name="From">The older side as asked for.</param>
/// <param name="To">The newer side as asked for.</param>
/// <param name="Identical">Nothing differs (no node in <paramref name="Nodes"/> has a change).</param>
/// <param name="Summary">How many nodes changed, were added, removed or moved, and how many changed their style.</param>
/// <param name="Nodes">Every node of either side, the unchanged ones included (flagged <c>unchanged</c>), in reading order.</param>
/// <param name="FieldsKnown">False when DynamicFields could not be asked: labels are then the value keys, kinds are guessed.</param>
public sealed record RevisionDiff(string Subject, string SubjectId, RevisionSide From, RevisionSide To, bool Identical,
    DiffSummary Summary, IReadOnlyList<NodeDiff> Nodes, bool FieldsKnown);

/// <summary>
/// One side of a diff. <paramref name="Revision"/> is null for a side that is no stored revision (<c>working</c>: the post as
/// it is now; <c>published</c>: what readers get now), as <paramref name="Label"/> says.
/// </summary>
/// <param name="Label"><c>revision</c>, <c>working</c>, <c>published</c> or <c>accepted</c>.</param>
public sealed record RevisionSide(int? Revision, string Label, string? By, DateTimeOffset? At, string? State, string SchemaId, int SchemaVersion);

public sealed record DiffSummary(int Changed, int Added, int Removed, int Moved, int StyleChanged);

/// <summary>Change kinds of a node and of a value.</summary>
public static class DiffChange
{
    public const string Unchanged = "unchanged", Changed = "changed", Added = "added", Removed = "removed";
}

/// <summary>
/// One node (a content, a block, an image of a gallery, the post's root <c>$root</c>), matched by its node id.
/// </summary>
/// <param name="Change"><c>unchanged</c>, <c>changed</c> (its values, style or field version), <c>added</c> or <c>removed</c>.</param>
/// <param name="Moved">It sits under another parent, or in another place among the nodes both sides have.</param>
/// <param name="FieldKey">Its field (the newer side's; the older one's for a removed node).</param>
/// <param name="FieldTitle">The field's title as DynamicFields publishes it; the key when unknown.</param>
/// <param name="Title">A short text of the node (its title, heading, caption, alt or first text).</param>
/// <param name="ParentId">Its parent's node id on the side it is listed by (the newer one, or the older for a removed node); null at the top.</param>
/// <param name="FromParentId">Its parent's node id on the older side, when it moved there from elsewhere.</param>
/// <param name="Depth">0 for the root (or a content's own node), 1 for what it holds, and so on.</param>
/// <param name="ContentId">In a post's diff: the shared content whose values hold this node (null for the post's root); restore goes there.</param>
/// <param name="Values">The values that differ (all of them for an added or removed node).</param>
/// <param name="Style">Style changes, listed apart from the values (dotted paths such as <c>desktop.span</c>).</param>
public sealed record NodeDiff(string NodeId, string Change, bool Moved, string FieldKey, int FieldVersion, int? FromFieldVersion,
    string FieldTitle, string Title, string? ParentId, string? FromParentId, int Depth, Guid? ContentId,
    IReadOnlyList<ValueDiff> Values, IReadOnlyList<StyleChange> Style);

/// <summary>
/// One value of a node that differs.
/// </summary>
/// <param name="Key">Its key in the node's values.</param>
/// <param name="Label">Its label as DynamicFields publishes it; the key when unknown.</param>
/// <param name="Kind">DynamicFields' kind of the value (<c>Text</c>, <c>RichText</c>, <c>Asset</c>, <c>Date</c>, ...); <c>Unknown</c> when it was not told.</param>
/// <param name="Change"><c>changed</c>, <c>added</c> or <c>removed</c>.</param>
/// <param name="Before">The older value as stored (null when added).</param>
/// <param name="After">The newer value as stored (null when removed).</param>
/// <param name="Texts">For text and rich text: the word-level changes, one entry per language of a value kept per language.</param>
/// <param name="Assets">For an asset (or a list of them): the file, its Storage version and its texts, before and after.</param>
public sealed record ValueDiff(string Key, string Label, string Kind, string Change, JsonElement? Before, JsonElement? After,
    IReadOnlyList<TextDiff>? Texts, IReadOnlyList<AssetChange>? Assets);

/// <summary>
/// Word-level changes of one text. <paramref name="Language"/> is null for a plain value, else the language of a value kept
/// per language. <paramref name="FormatOnly"/>: a rich text whose words are the same but whose markup (bold, links...) changed.
/// </summary>
public sealed record TextDiff(string? Language, IReadOnlyList<WordChange> Words, bool FormatOnly);

/// <summary>A run of text: <c>equal</c>, <c>insert</c> or <c>delete</c>. Whitespace is kept, so joining the runs gives either side.</summary>
public sealed record WordChange(string Op, string Text)
{
    public const string Equal = "equal", Insert = "insert", Delete = "delete";
}

/// <summary>An asset of a value, before and after (one entry per position of a list of assets).</summary>
public sealed record AssetChange(AssetRef? Before, AssetRef? After);

/// <summary>
/// A file as a value refers to it: the Storage item id, the file version when the value pins one (null: the current
/// version), and the texts that go with it in the same node (caption, alternative text, credit).
/// </summary>
public sealed record AssetRef(string FileId, int? FileVersion, string? Caption, string? Alt, string? Credit)
{
    /// <summary>Set when the value is the placeholder of a withdrawn file: <c>legal</c>, <c>rights</c> or <c>editorial</c>.</summary>
    public string? Withdrawn { get; init; }
}

/// <summary>One style value that differs, by its dotted path in the node's style.</summary>
public sealed record StyleChange(string Path, string Change, JsonElement? Before, JsonElement? After);

/// <summary>What the differ knows of a field version (from DynamicFields): its title and each value's label and kind.</summary>
public sealed record DiffField(string Title, IReadOnlyDictionary<string, DiffValueInfo> Values);

/// <summary>A value of a field: its label, its kind (DynamicFields' <c>PropertyKind</c> name) and whether it is a list.</summary>
public sealed record DiffValueInfo(string Label, string Kind, bool Multiple = false);
