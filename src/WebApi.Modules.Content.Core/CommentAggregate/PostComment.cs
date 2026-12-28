using soft.square.net.WebApi.Modules.Content.Core;

namespace soft.square.net.WebApi.Modules.Content.Core.CommentAggregate;

/// <summary>
/// A comment on one block of a post (<see cref="NodeId"/>: <see cref="RootNode"/> for the post's own values, else a node of its
/// document), written by someone who sees the post and read by the same people, never by readers. A comment either starts a
/// thread (<see cref="ParentId"/> null) or replies to a thread's first comment; a thread is resolved or reopened as a whole
/// through its first comment. Comments are kept apart from the Post, so commenting never changes the post's version or
/// clashes with someone saving it.
/// </summary>
public sealed class PostComment : AggregateRoot<Guid>, ITenantOwned
{
    public const string RootNode = "$root";
    public const int MaxText = 2000, MaxNode = 64, MaxUserId = 64;

    private PostComment() { } // EF Core

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    public string NodeId { get; private set; } = RootNode;
    /// <summary>The first comment of the thread this one replies to; null for the first comment itself.</summary>
    public Guid? ParentId { get; private set; }
    public string Author { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>On a thread's first comment: when and by whom the thread was resolved; null while it is open.</summary>
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string? ResolvedBy { get; private set; }

    public bool IsThreadStart => ParentId is null;
    public bool IsResolved => ResolvedAt is not null;

    public static PostComment Start(int postId, string nodeId, string author, string text, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        PostId = postId,
        NodeId = Node(nodeId),
        Author = Who(author),
        Text = Clean(text),
        CreatedAt = now.ToUniversalTime()
    };

    /// <summary>A reply: on the thread's block, by anyone who may comment. Replying to a resolved thread is refused: reopen it first.</summary>
    public static PostComment Reply(PostComment threadStart, string author, string text, DateTimeOffset now)
    {
        if (!threadStart.IsThreadStart) throw new DomainException(Texts.T("A reply goes to the first comment of a thread."));
        if (threadStart.IsResolved) throw new DomainException(Texts.T("This thread is resolved: reopen it to reply."));
        return new PostComment
        {
            Id = Guid.CreateVersion7(now),
            PostId = threadStart.PostId,
            NodeId = threadStart.NodeId,
            ParentId = threadStart.Id,
            Author = Who(author),
            Text = Clean(text),
            CreatedAt = now.ToUniversalTime()
        };
    }

    public void Resolve(string by, DateTimeOffset now)
    {
        if (!IsThreadStart) throw new DomainException(Texts.T("Only a whole thread is resolved."));
        if (IsResolved) return;
        ResolvedBy = Who(by);
        ResolvedAt = now.ToUniversalTime();
    }

    public void Reopen()
    {
        if (!IsThreadStart) throw new DomainException(Texts.T("Only a whole thread is reopened."));
        ResolvedAt = null;
        ResolvedBy = null;
    }

    private static string Clean(string? text)
    {
        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0) throw new DomainException(Texts.T("A comment needs a text."));
        if (trimmed.Length > MaxText) throw new DomainException(Texts.T("A comment is {0} characters at most.", MaxText));
        return trimmed;
    }

    private static string Node(string? nodeId)
    {
        var node = nodeId?.Trim() ?? "";
        if (node.Length == 0 || node.Length > MaxNode) throw new DomainException(Texts.T("A comment belongs to a block of the post."));
        return node;
    }

    private static string Who(string? user) =>
        string.IsNullOrWhiteSpace(user) || user.Length > MaxUserId ? throw new DomainException(Texts.T("A comment needs its author.")) : user;
}
