namespace soft.square.net.WebApi.Modules.Content.Core.CommentAggregate;

/// <summary>Every comment of a post, oldest first (untracked: for reading).</summary>
public sealed class PostCommentsByPostSpec : Specification<PostComment>
{
    public PostCommentsByPostSpec(int postId) => Query.Where(c => c.PostId == postId).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).AsNoTracking();
}

/// <summary>One comment, tracked (for changing it).</summary>
public sealed class PostCommentByIdSpec : SingleResultSpecification<PostComment>
{
    public PostCommentByIdSpec(Guid id) => Query.Where(c => c.Id == id);
}
