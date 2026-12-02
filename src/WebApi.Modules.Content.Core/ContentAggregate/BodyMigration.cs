using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;

/// <summary>
/// The one-time migration of a post into one body (Module.Seo's rollout, phase 2, "The body moves into the document"):
/// a new <c>block.body</c> content made for the post holds what sat at the top of the post, in the same order, and the
/// post's old plain body text (<see cref="Post.Body"/>, which was never part of the document) becomes the body's first
/// paragraph. The documents are wrapped the same way, so readers get the same text, now rendered and checked like any
/// other value. The tray, and the post's root values, do not change.
/// <para>The new contents follow the post's state, as <see cref="PostSplit"/> did: accepted and pinned to revision 1 when
/// the post is scheduled or published (the live paragraph is the live text; a different working text is revision 2),
/// waiting for the Desk when it is approved, otherwise in the pipeline's start stage.</para>
/// <para>A post qualifies when it uses shared contents, has a kind (not <see cref="PostDocument.LegacySchemaId"/>) and no
/// body at its top yet: running it again changes nothing. <see cref="Backup"/> holds what the revert needs.</para>
/// </summary>
public static class BodyMigration
{
    /// <summary>The node id of the body it makes (another one when the post already uses it).</summary>
    public const string BodyNodeId = PostDocument.BodyNodeId;

    /// <summary>The node id of the paragraph made from the old body text.</summary>
    public const string TextNodeId = PostDocument.TextNodeId;

    /// <summary>The version of <c>block.paragraph</c> it names when the post has none of its own to copy.</summary>
    public const int DefaultFieldVersion = PostDocument.ParagraphVersion;

    /// <summary>What the migration did to one post: the contents it made and what the post was before.</summary>
    public sealed record Result(IReadOnlyList<ContentItem> Created, PostBodyBackup Backup);

    /// <summary>
    /// The kind a wrapped post moves to: its newest version (<paramref name="KindVersion"/>), whose one child is
    /// <c>block.body</c> at <paramref name="BodyVersion"/>. A post's kind validates its children, so a wrapped post left on
    /// a version without the body would be refused by DynamicFields, and its displays would not draw the body.
    /// </summary>
    public sealed record Target(int KindVersion, int BodyVersion);

    /// <summary>Whether the post is one to wrap (see the class).</summary>
    public static bool Qualifies(Post post, IReadOnlyDictionary<Guid, ContentItem> contents) =>
        post.ContentsSplit
        && post.SchemaId != PostDocument.LegacySchemaId
        && !post.Contents.Any(c => !c.InTray && c.ParentId is null && contents.TryGetValue(c.ContentId, out var item) && BodyTree.IsBody(item.FieldKey));

    /// <summary>
    /// Wraps the post (when it <see cref="Qualifies"/>) and moves it to <paramref name="target"/>, its kind's version with
    /// the body; null when it does not qualify.
    /// </summary>
    public static Result? Wrap(Post post, IReadOnlyDictionary<Guid, ContentItem> contents, PipelineDefinition pipeline, Target target,
        DateTimeOffset now)
    {
        if (!Qualifies(post, contents)) return null;
        var backup = PostBodyBackup.Of(post, now);

        var accepted = post.State is PostState.Scheduled or PostState.Published;
        var stage = accepted
            ? pipeline.OfKind(StageKind.Accepted).First().Key
            : post.State is PostState.Approved or PostState.AwaitingDeskReapproval
                ? pipeline.OfKind(StageKind.Review).FirstOrDefault()?.Key ?? pipeline.StartStage
                : pipeline.StartStage;
        var taken = new HashSet<string>(contents.Values.Select(c => c.NodeId), StringComparer.Ordinal);
        var kind = post.PostKind;

        var created = new List<ContentItem>();
        var bodyNode = new PostNode(FreeId(BodyNodeId, taken), kind, BodyTree.Body, target.BodyVersion, Empty(), Empty(), []);
        var body = ContentItem.Migrate(post, bodyNode, stage, accepted, now);
        created.Add(body);

        // The old plain body: the live text (when published) is revision 1, the working text revision 2 when it differs.
        var paragraphVersion = contents.Values.Where(c => c.FieldKey == BodyTree.Paragraph).Select(c => c.FieldVersion).DefaultIfEmpty(DefaultFieldVersion).Max();
        var working = post.Body;
        var live = accepted && post.PublishedBody is { } published ? published : working;
        ContentItem? text = null;
        if (!string.IsNullOrWhiteSpace(working) || !string.IsNullOrWhiteSpace(live))
        {
            var id = FreeId(TextNodeId, taken);
            PostNode Paragraph(string value) => new(id, kind, BodyTree.Paragraph, paragraphVersion,
                JsonSerializer.SerializeToElement(new Dictionary<string, string> { [BodyTree.ParagraphTextKey] = value }), Empty(), []);
            text = ContentItem.Migrate(post, Paragraph(string.IsNullOrWhiteSpace(live) ? working : live), stage, accepted, now);
            if (accepted && live != working && !string.IsNullOrWhiteSpace(working)) text.MigrateRevision(Paragraph(working), now);
            created.Add(text);
        }

        // The new tree: the body first, holding the paragraph and what was at the top; what sat deeper keeps its place.
        var refs = new List<ContentRef> { new(body.Id) };
        if (text is not null) refs.Add(new ContentRef(text.Id, Parent: body.Id));
        foreach (var link in post.Contents.Where(c => !c.InTray))
            refs.Add(link.ToRef() with { Parent = link.ParentId ?? body.Id });
        refs.AddRange(post.Contents.Where(c => c.InTray).Select(c => c.ToRef()));

        var pins = post.Contents.Where(c => c.PinnedRevision is not null).ToDictionary(c => c.ContentId, c => c.PinnedRevision!.Value);
        if (accepted)
        {
            pins[body.Id] = 1;
            if (text is not null) pins[text.Id] = 1;
        }

        var document = post.Working;
        var workingDocument = Wrapped(document, bodyNode with { NodeId = body.NodeId }, text?.Node, target.KindVersion);
        PostDocument? publishedDocument = null;
        List<PublishedPin>? publishedPins = null;
        if (post.PublishedDocumentJson is { Length: > 0 } json && json != "{}"
            && JsonSerializer.Deserialize<PostDocument>(json, PostJson.Options) is { } liveDocument && liveDocument.SchemaId != PostDocument.LegacySchemaId)
        {
            var liveText = text is null ? null : text.RevisionNode(1);
            publishedDocument = Wrapped(liveDocument, bodyNode with { NodeId = body.NodeId }, liveText, target.KindVersion);
            publishedPins = [.. post.PublishedPins, new PublishedPin(body.Id, 1)];
            if (text is not null) publishedPins.Add(new PublishedPin(text.Id, 1));
        }

        post.WrapBody(refs, pins, workingDocument, publishedDocument, publishedPins,
            MoveBodyTranslations(post.Translations, text?.NodeId), MoveBodyTranslations(post.PublishedTranslations, text?.NodeId));
        return new Result(created, backup);
    }

    /// <summary>
    /// The document with its top children inside the body, after the paragraph, at the kind's version with the body: the
    /// same as assembling the new tree, because the top children were the post's placed contents in order.
    /// </summary>
    private static PostDocument Wrapped(PostDocument document, PostNode body, PostNode? text, int kindVersion) =>
        document with
        {
            SchemaVersion = kindVersion,
            Children = [body with { Children = [.. text is null ? [] : new[] { text }, .. document.Children ?? []] }],
        };

    /// <summary>A translation of the old plain body (the root's <c>body</c>) becomes the paragraph's text.</summary>
    private static IReadOnlyList<PostTranslation> MoveBodyTranslations(IReadOnlyList<PostTranslation> translations, string? textNode) =>
        [.. translations.Select(t =>
        {
            if (textNode is null || !t.Nodes.TryGetValue(PostTranslationRules.RootId, out var root)
                || !root.TryGetValue(PostTranslationRules.BodyKey, out var body)) return t;
            var nodes = t.Nodes.ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
            nodes[PostTranslationRules.RootId] = root.Where(v => v.Key != PostTranslationRules.BodyKey)
                .ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
            nodes[textNode] = new Dictionary<string, TranslatedText>(StringComparer.Ordinal) { [BodyTree.ParagraphTextKey] = body };
            return t with { Nodes = nodes };
        })];

    private static string FreeId(string wanted, HashSet<string> taken)
    {
        var id = wanted;
        for (var i = 2; !taken.Add(id); i++) id = $"{wanted}-{i}";
        return id;
    }

    private static JsonElement Empty() => JsonSerializer.SerializeToElement(new { });
}
