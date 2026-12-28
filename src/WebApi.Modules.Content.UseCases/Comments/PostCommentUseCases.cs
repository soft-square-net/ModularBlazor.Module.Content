using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.CommentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Comments;

/// <summary>One comment on a block of a post. A thread is its first comment (<c>ParentId</c> null) and the replies that point at it.</summary>
/// <param name="NodeId"><c>$root</c> for the post's own values, else the node id of a block of its document.</param>
/// <param name="ResolvedAt">On a thread's first comment: set while the thread is resolved.</param>
public sealed record PostCommentDto(Guid Id, int PostId, string NodeId, Guid? ParentId, string Author, string Text, DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt, string? ResolvedBy);

/// <summary>Who may comment on a post (anyone who sees it) and the blocks a comment can belong to (the root and every node of its document).</summary>
public sealed class PostCommentRules(IReadRepository<Post> posts, PostDetails details)
{
    /// <summary>The post, when the caller sees it; null otherwise (so it reads as not found).</summary>
    public async Task<(Post Post, HashSet<string> Nodes)?> FindAsync(int postId, CancellationToken ct)
    {
        if (await posts.FirstOrDefaultAsync(new PostByIdReadSpec(postId), ct) is not { } post || !await details.SeesAsync(post, ct)) return null;
        var document = PostDetails.ReadDocument(post.DocumentJson, post.Title, post.Body, $"Post {postId} has an invalid document.");
        var nodes = new HashSet<string>(StringComparer.Ordinal) { PostComment.RootNode };
        void Walk(IReadOnlyList<PostNode>? children)
        {
            foreach (var node in children ?? [])
            {
                if (!string.IsNullOrWhiteSpace(node.NodeId)) nodes.Add(node.NodeId);
                Walk(node.Children);
            }
        }
        Walk(document.Children);
        return (post, nodes);
    }

    public static Result<T> NotFound<T>(int postId) => Result<T>.NotFound(Texts.T("Post {0} was not found.", postId));

    public static PostCommentDto ToDto(PostComment c) =>
        new(c.Id, c.PostId, c.NodeId, c.ParentId, c.Author, c.Text, c.CreatedAt, c.ResolvedAt, c.ResolvedBy);
}

/// <summary>The comments on a post's blocks, oldest first, for callers who see the post.</summary>
public sealed record ListPostCommentsQuery(int PostId) : IQuery<Result<IReadOnlyList<PostCommentDto>>>;

public sealed class ListPostCommentsHandler(PostCommentRules rules, IReadRepository<PostComment> comments)
    : IQueryHandler<ListPostCommentsQuery, Result<IReadOnlyList<PostCommentDto>>>
{
    public async ValueTask<Result<IReadOnlyList<PostCommentDto>>> Handle(ListPostCommentsQuery query, CancellationToken ct)
    {
        if (await rules.FindAsync(query.PostId, ct) is null) return PostCommentRules.NotFound<IReadOnlyList<PostCommentDto>>(query.PostId);
        var list = await comments.ListAsync(new PostCommentsByPostSpec(query.PostId), ct);
        return Result<IReadOnlyList<PostCommentDto>>.Success([.. list.Select(PostCommentRules.ToDto)]);
    }
}

/// <summary>Starts a thread on a block (<c>ParentId</c> null) or replies to one. Does not change the post or its version.</summary>
public sealed record AddPostCommentCommand(int PostId, string NodeId, string Text, Guid? ParentId) : ICommand<Result<PostCommentDto>>;

public sealed class AddPostCommentHandler(PostCommentRules rules, IRepository<PostComment> comments, PostAccess access)
    : ICommandHandler<AddPostCommentCommand, Result<PostCommentDto>>
{
    public async ValueTask<Result<PostCommentDto>> Handle(AddPostCommentCommand command, CancellationToken ct)
    {
        if (await rules.FindAsync(command.PostId, ct) is not { } found) return PostCommentRules.NotFound<PostCommentDto>(command.PostId);
        PostComment comment;
        if (command.ParentId is { } parentId)
        {
            var parent = await comments.FirstOrDefaultAsync(new PostCommentByIdSpec(parentId), ct);
            if (parent is null || parent.PostId != command.PostId) return Result<PostCommentDto>.NotFound(Texts.T("The comment was not found."));
            comment = PostComment.Reply(parent, access.Me, command.Text, access.Now);
        }
        else
        {
            if (!found.Nodes.Contains(command.NodeId?.Trim() ?? ""))
                return Result<PostCommentDto>.Invalid(new ValidationError(nameof(command.NodeId), Texts.T("The post has no block '{0}'.", command.NodeId)));
            comment = PostComment.Start(command.PostId, command.NodeId!, access.Me, command.Text, access.Now);
        }
        await comments.AddAsync(comment, ct);
        return PostCommentRules.ToDto(comment);
    }
}

/// <summary>Resolves a thread, or reopens it. Anyone who sees the post may.</summary>
public sealed record SetPostCommentResolvedCommand(int PostId, Guid CommentId, bool Resolved) : ICommand<Result<PostCommentDto>>;

public sealed class SetPostCommentResolvedHandler(PostCommentRules rules, IRepository<PostComment> comments, PostAccess access)
    : ICommandHandler<SetPostCommentResolvedCommand, Result<PostCommentDto>>
{
    public async ValueTask<Result<PostCommentDto>> Handle(SetPostCommentResolvedCommand command, CancellationToken ct)
    {
        if (await rules.FindAsync(command.PostId, ct) is null) return PostCommentRules.NotFound<PostCommentDto>(command.PostId);
        var comment = await comments.FirstOrDefaultAsync(new PostCommentByIdSpec(command.CommentId), ct);
        if (comment is null || comment.PostId != command.PostId) return Result<PostCommentDto>.NotFound(Texts.T("The comment was not found."));
        if (command.Resolved) comment.Resolve(access.Me, access.Now); else comment.Reopen();
        await comments.UpdateAsync(comment, ct);
        return PostCommentRules.ToDto(comment);
    }
}
