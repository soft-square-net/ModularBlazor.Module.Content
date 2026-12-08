using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>
/// Changes which contents a post uses, and their order, as an edit of the post: by whoever may edit it now (owner, assigned
/// reviewer, Desk: <see cref="PostEditors"/>), with the same effects (Desk's edit cancels a schedule and needs re-approval).
/// A newly used content must be one the caller sees, not archived, and its node id must be new to the post.
/// </summary>
public sealed class PostContentEditing(IContentStore store, PostContents postContents, PostEditors editors, ContentAccess access)
{
    public async Task<Result> EditAsync(Post post, IReadOnlyList<ContentRef> next, IReadOnlyDictionary<string, string>? slugs,
        IReadOnlyDictionary<Guid, ContentItem>? added, CancellationToken ct)
    {
        var role = await editors.RoleAsync(post, ct);
        if (!role.IsSuccess) return ToResult(role);

        var contents = await postContents.LoadAsync(post, ct);
        foreach (var (id, content) in added ?? new Dictionary<Guid, ContentItem>()) contents[id] = content;
        var current = post.ContentLinks.Select(c => c.ContentId).ToHashSet();
        var missing = next.Select(n => n.ContentId).Where(id => !contents.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            foreach (var content in await store.ContentsAsync(missing, ct)) contents[content.Id] = content;
        foreach (var wanted in next.Where(n => !current.Contains(n.ContentId)))
        {
            if (!contents.TryGetValue(wanted.ContentId, out var content) || !await access.SeesAsync(content, ct))
                return Result.NotFound(Texts.T("Content {0} was not found.", wanted.ContentId));
            if (content.IsArchived) return Result.Conflict(Texts.T("Content {0} is archived: it cannot be used by another post.", wanted.ContentId));
        }
        PostComposition.RequireUniqueNodes(next.Select(n => contents[n.ContentId]));
        PostContents.RequireTree(next, contents);
        var working = PostContents.Working(post, next, contents);
        post.Edit(role.Value, access.Me, access.Now, editors.EditWindow, new PostChange(Document: working, Contents: next, Slugs: slugs));
        return Result.Success();
    }

    private static Result ToResult(Result<PostEditor> failure) => failure.Status switch
    {
        ResultStatus.Forbidden => Result.Forbidden([.. failure.Errors]),
        ResultStatus.NotFound => Result.NotFound([.. failure.Errors]),
        _ => Result.Conflict([.. failure.Errors])
    };
}

/// <summary>
/// Use a content of the library in a post, at <see cref="Index"/> (the end by default) among what <see cref="Parent"/>
/// holds (a body or section of the post; none: the top), or in its tray (<see cref="InTray"/>).
/// </summary>
public sealed record AttachPostContentCommand(int Id, int Version, Guid ContentId, int? Index, bool Required = true, Guid? Parent = null,
    bool InTray = false) : ICommand<Result<PostDetail>>;

public sealed class AttachPostContentHandler(PostChanges changes, PostContentEditing editing) : ICommandHandler<AttachPostContentCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(AttachPostContentCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, post =>
        {
            var next = post.Contents.Select(c => c.ToRef()).ToList();
            if (next.Any(c => c.ContentId == command.ContentId)) return Task.FromResult(Result.Conflict(Texts.T("The post already uses this content.")));
            var parent = command.InTray ? null : command.Parent;
            next.Insert(PostContentTree.InsertAt(next, parent, command.Index), new ContentRef(command.ContentId, command.Required, parent, command.InTray));
            return editing.EditAsync(post, next, null, null, ct);
        }, ct);
}

/// <summary>
/// Stop using a content in a post (it stays in the library). What sat in it (a body or a section) takes its place in its
/// container.
/// </summary>
public sealed record DetachPostContentCommand(int Id, int Version, Guid ContentId) : ICommand<Result<PostDetail>>;

public sealed class DetachPostContentHandler(PostChanges changes, PostContentEditing editing) : ICommandHandler<DetachPostContentCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(DetachPostContentCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, post =>
        {
            var gone = post.Contents.FirstOrDefault(c => c.ContentId == command.ContentId);
            var next = post.Contents.Where(c => c.ContentId != command.ContentId)
                .Select(c => gone is not null && c.ParentId == command.ContentId ? c.ToRef() with { Parent = gone.ParentId } : c.ToRef()).ToList();
            if (gone is null) return Task.FromResult(Result.NotFound(Texts.T("The post does not use this content.")));
            return editing.EditAsync(post, next, null, null, ct);
        }, ct);
}

/// <summary>
/// Put a post's contents in a new reading order and shape (the body outline): <see cref="Contents"/> lists every one of
/// them once, each with the body or section it sits in (listed before it) or in the tray; a content's <c>Required</c>
/// flag may change with it.
/// </summary>
public sealed record ReorderPostContentsCommand(int Id, int Version, IReadOnlyList<ContentRef> Contents) : ICommand<Result<PostDetail>>;

public sealed class ReorderPostContentsHandler(PostChanges changes, PostContentEditing editing)
    : ICommandHandler<ReorderPostContentsCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(ReorderPostContentsCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, post =>
        {
            var current = post.ContentLinks.Select(c => c.ContentId).OrderBy(id => id).ToList();
            var given = (command.Contents ?? []).Select(c => c.ContentId).OrderBy(id => id).ToList();
            if (!current.SequenceEqual(given))
                return Task.FromResult(Result.Invalid(new ValidationError(Texts.T("List every content of the post once: use attach and detach to change which."))));
            return editing.EditAsync(post, command.Contents!, null, null, ct);
        }, ct);
}

/// <summary>Set a post's URL slugs, one per culture (the ones left out are removed). A slug is unique per culture in the tenant.</summary>
public sealed record SetPostSlugsCommand(int Id, int Version, IReadOnlyDictionary<string, string> Slugs) : ICommand<Result<PostDetail>>;

public sealed class SetPostSlugsHandler(PostChanges changes, PostContentEditing editing, IContentStore store)
    : ICommandHandler<SetPostSlugsCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(SetPostSlugsCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var slugs = (command.Slugs ?? new Dictionary<string, string>())
                .ToDictionary(s => s.Key.Trim(), s => (s.Value ?? "").Trim(), StringComparer.OrdinalIgnoreCase);
            foreach (var (culture, slug) in slugs)
                if (await store.SlugOwnerAsync(culture, slug, post.Id, ct) is { } other)
                    return Result.Conflict(Texts.T("Post {0} already has the slug '{1}' in '{2}'.", other, slug, culture));
            var current = post.Contents.Select(c => c.ToRef()).ToList();
            return await editing.EditAsync(post, current, slugs, null, ct);
        }, ct);
}

/// <summary>Where a new content goes in a post's reading order.</summary>
public static class PostContentTree
{
    /// <summary>
    /// The reading-order index for a new content at <paramref name="index"/> among what <paramref name="parent"/> holds
    /// (the top of the post when null; the end when no index): before that sibling, or after the last one and all it holds.
    /// The tray's contents stay at the end of the reading order.
    /// </summary>
    public static int InsertAt(IReadOnlyList<ContentRef> order, Guid? parent, int? index)
    {
        var byId = order.ToDictionary(o => o.ContentId);
        bool Within(ContentRef c)
        {
            if (c.InTray) return false;
            if (parent is null) return true;
            for (var at = c.Parent; at is not null; at = byId.TryGetValue(at.Value, out var up) ? up.Parent : null)
                if (at == parent) return true;
            return false;
        }
        var position = 0;
        if (parent is { } p)
        {
            position = order.ToList().FindIndex(o => o.ContentId == p) + 1;
            if (position == 0) throw new DomainException(Texts.T("The body or section is not one of the post's contents."));
        }
        var siblings = 0;
        while (position < order.Count && Within(order[position]))
        {
            if (order[position].Parent == parent)
            {
                if (index is { } i && siblings == i) return position;
                siblings++;
            }
            position++;
        }
        return position;
    }
}
