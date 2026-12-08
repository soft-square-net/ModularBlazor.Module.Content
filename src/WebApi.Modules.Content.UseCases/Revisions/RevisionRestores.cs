using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Revisions;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.RichText;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Revisions;

/// <summary>
/// Bring back a content's earlier revision as a new one (history is never rewritten): all its values, or with
/// <see cref="NodeId"/> one node of it (its values and style), or with <see cref="Key"/> too one value of that node (a value
/// the earlier revision did not have is removed). The normal edit: the stage's editors only, the version the caller saw
/// (409 when it changed), the lock, and the pipeline's move on edit.
/// </summary>
public sealed record RestoreContentRevisionCommand(Guid Id, int Version, int Revision, string? NodeId = null, string? Key = null)
    : ICommand<Result<ContentDetail>>;

public sealed class RestoreContentRevisionHandler(ContentChanges changes, IContentStore store, ContentAccess access, ContentPipelines pipelines,
    RichTextRights richText, RichTextGuard guard)
    : ICommandHandler<RestoreContentRevisionCommand, Result<ContentDetail>>
{
    public async ValueTask<Result<ContentDetail>> Handle(RestoreContentRevisionCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async content =>
        {
            var stage = ContentPipelines.StageOf(await pipelines.CurrentAsync(ct), content);
            var allowed = await access.RequireAsync(content, stage.Editors, $"edit this content in stage '{stage.Key}'", ct);
            if (!allowed.IsSuccess) return allowed;
            if (command.Revision < 1 || command.Revision > content.Revision)
                return Result.NotFound(Texts.T("Content {0} has no revision {1}.", content.Id, command.Revision));
            var earlier = await store.RevisionAsync(content.Id, command.Revision, ct);
            if (earlier is null) return Result.NotFound(Texts.T("Content {0} has no revision {1}.", content.Id, command.Revision));
            var values = command.NodeId is null && command.Key is null
                ? earlier
                : RevisionRestore.Node(content.Node, earlier, command.NodeId ?? content.NodeId, command.Key);
            var level = await richText.ForContentAsync(content, ct);
            var checkedValues = await guard.NodeAsync(values with { NodeId = content.NodeId }, RichTextNodes.ById(content.Node),
                _ => Task.FromResult(level), ct, alsoKept: RichTextNodes.ById(values));
            if (!checkedValues.IsSuccess) return checkedValues.AsResult();
            content.Restore(access.Me, checkedValues.Value, command.Revision, stage, access.Now);
            return Result.Success();
        }, ct);
}

/// <summary>
/// Bring back a post's earlier revision, as new revisions (history is never rewritten):
/// <list type="bullet">
/// <item>the whole revision (no <see cref="NodeId"/>, or <c>$root</c> without <see cref="Key"/>): its title, root values,
/// the arrangement of its contents, and every content's values as they were then (each content that differs gets a new
/// revision, by its own edit rights; a content deleted since stops it with 409);</item>
/// <item>one root value (<c>$root</c> and <see cref="Key"/>);</item>
/// <item>one node of a content the post uses now (its values and style), or one value of it (<see cref="Key"/>): a new
/// revision of that content, by the content's edit rights.</item>
/// </list>
/// The post's version is checked (409); the root and the arrangement need the post's edit right (owner, reviewer, Desk:
/// a Desk restore cancels a schedule and needs re-approval, like any Desk edit).
/// </summary>
public sealed record RestorePostRevisionCommand(int Id, int Version, int Revision, string? NodeId = null, string? Key = null)
    : ICommand<Result<PostDetail>>;

public sealed class RestorePostRevisionHandler(PostChanges changes, IContentStore store, PostContents postContents, PostEditors editors,
    ContentAccess access, ContentPipelines pipelines, RichTextRights richText, RichTextGuard guard)
    : ICommandHandler<RestorePostRevisionCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(RestorePostRevisionCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var revision = await store.PostRevisionAsync(post.Id, command.Revision, ct);
            if (revision is null) return Result.NotFound(Texts.T("Post {0} has no revision {1}.", post.Id, command.Revision));
            var earlier = PostAssetPins.Strip(revision.Document);
            var contents = await postContents.LoadAsync(post, ct);
            var root = command.NodeId is null || command.NodeId == PostTranslationRules.RootId;
            if (!root) return await RestoreNodeAsync(post, revision, contents, command, ct);

            var role = await editors.RoleAsync(post, ct);
            if (!role.IsSuccess)
                return role.Status == ResultStatus.Forbidden ? Result.Forbidden([.. role.Errors]) : Result.Conflict([.. role.Errors]);
            if (command.Key is { } key)
            {
                var working = post.Working;
                var restored = await guard.ValuesAsync(working.SchemaId, working.SchemaVersion, working.Content,
                    RevisionRestore.WithValue(working.Content, earlier.Content, key), await richText.ForPostAsync(post, ct), ct,
                    RichTextNodes.Texts(earlier.Content));
                if (!restored.IsSuccess) return restored.AsResult();
                post.Edit(role.Value, access.Me, access.Now, editors.EditWindow,
                    new PostChange(Document: working with { Content = restored.Value }) { RestoredFrom = revision.Revision });
                return Result.Success();
            }
            return await RestoreWholeAsync(post, role.Value, revision, contents, ct);
        }, ct);

    private async Task<Result> RestoreWholeAsync(Post post, PostEditor role, PostRevision revision, Dictionary<Guid, ContentItem> contents,
        CancellationToken ct)
    {
        var earlier = PostAssetPins.Strip(revision.Document);
        var refs = revision.Contents ?? [.. post.Contents.Select(c => c.ToRef())];
        var missing = refs.Select(r => r.ContentId).Where(id => !contents.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            foreach (var found in await store.ContentsAsync(missing, ct)) contents[found.Id] = found;
        var used = post.ContentLinks.Select(l => l.ContentId).ToHashSet();
        foreach (var wanted in refs)
        {
            if (!contents.TryGetValue(wanted.ContentId, out var content))
                return Result.Conflict(Texts.T("Content {0} of revision {1} no longer exists: it cannot be restored.", wanted.ContentId, revision.Revision));
            if (!used.Contains(wanted.ContentId) && (!await access.SeesAsync(content, ct) || content.IsArchived))
                return Result.Conflict(Texts.T("Content {0} of revision {1} is archived or out of your reach: it cannot be used again.", wanted.ContentId, revision.Revision));
        }

        // Each content's values as the revision's document held them (what sits in a body or section is a content of its own).
        var contentNodes = refs.Select(r => contents[r.ContentId].NodeId).ToHashSet(StringComparer.Ordinal);
        var earlierRoot = RevisionDiffer.RootOf(earlier, post.PostKind);
        var pipeline = await pipelines.CurrentAsync(ct);
        foreach (var wanted in refs)
        {
            var content = contents[wanted.ContentId];
            if (RevisionRestore.Find(earlierRoot, content.NodeId) is not { } then) continue; // in the tray: not in the document
            var values = then with { Children = [.. (then.Children ?? []).Where(c => !contentNodes.Contains(c.NodeId))] };
            if (Same(values, content.Node)) continue;
            var stage = ContentPipelines.StageOf(pipeline, content);
            var allowed = await access.RequireAsync(content, stage.Editors, $"edit content '{content.Title}' in stage '{stage.Key}'", ct);
            if (!allowed.IsSuccess) return allowed;
            var level = await richText.ForContentAsync(content, ct);
            var checkedValues = await guard.NodeAsync(values with { NodeId = content.NodeId }, RichTextNodes.ById(content.Node),
                _ => Task.FromResult(level), ct, alsoKept: RichTextNodes.ById(values));
            if (!checkedValues.IsSuccess) return checkedValues.AsResult();
            content.RestoreFromPost(access.Me, checkedValues.Value, post.Id, revision.Revision, stage, access.Now);
        }

        var rootValues = await guard.ValuesAsync(earlier.SchemaId, earlier.SchemaVersion, post.Working.Content, earlier.Content,
            await richText.ForPostAsync(post, ct), ct, RichTextNodes.Texts(earlier.Content));
        if (!rootValues.IsSuccess) return rootValues.AsResult();
        PostComposition.RequireUniqueNodes(refs.Select(r => contents[r.ContentId]));
        PostContents.RequireTree(refs, contents);
        var working = PostContents.Working(post, refs, contents);
        working = working with { SchemaId = earlier.SchemaId, SchemaVersion = earlier.SchemaVersion, Content = rootValues.Value, Style = earlier.Style };
        var sameContents = refs.SequenceEqual(post.Contents.Select(c => c.ToRef()));
        post.Edit(role, access.Me, access.Now, editors.EditWindow, new PostChange(
            Title: revision.Title != post.Title ? revision.Title : null,
            Document: working,
            Contents: sameContents ? null : refs) { RestoredFrom = revision.Revision });
        return Result.Success();
    }

    private async Task<Result> RestoreNodeAsync(Post post, PostRevision revision, Dictionary<Guid, ContentItem> contents,
        RestorePostRevisionCommand command, CancellationToken ct)
    {
        var nodeId = command.NodeId!;
        var content = contents.Values.FirstOrDefault(c => RevisionRestore.Find(c.Node, nodeId) is not null);
        if (content is null) return Result.Conflict(Texts.T("No content of post {0} holds node '{1}' now: restore the whole revision to bring it back.", post.Id, nodeId));
        var stage = ContentPipelines.StageOf(await pipelines.CurrentAsync(ct), content);
        var allowed = await access.RequireAsync(content, stage.Editors, $"edit this content in stage '{stage.Key}'", ct);
        if (!allowed.IsSuccess) return allowed;
        var values = RevisionRestore.Node(content.Node, RevisionDiffer.RootOf(PostAssetPins.Strip(revision.Document), post.PostKind), nodeId, command.Key);
        var level = await richText.ForContentAsync(content, ct);
        var checkedValues = await guard.NodeAsync(values with { NodeId = content.NodeId }, RichTextNodes.ById(content.Node),
            _ => Task.FromResult(level), ct, alsoKept: RichTextNodes.ById(values));
        if (!checkedValues.IsSuccess) return checkedValues.AsResult();
        content.RestoreFromPost(access.Me, checkedValues.Value, post.Id, revision.Revision, stage, access.Now);
        return Result.Success();
    }

    private static bool Same(PostNode a, PostNode b) =>
        JsonSerializer.Serialize(a with { NodeId = b.NodeId }, Json) == JsonSerializer.Serialize(b, Json);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
