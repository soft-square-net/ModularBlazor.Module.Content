using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// What a post was before the body migration wrapped it (<c>BodyMigration</c>), one row per post (table
/// <c>post_body_backups</c>): its contents as a tree, its documents, its plain body and translations, the post version it
/// was wrapped at, and the contents the migration made. The revert puts all of it back (<see cref="Post.RestoreBeforeBody"/>)
/// and removes those contents, for posts nobody changed since. A post with a row is never wrapped again automatically,
/// reverted or not.
/// </summary>
public sealed class PostBodyBackup : EntityBase<int>, ITenantOwned
{
    private PostBodyBackup() { } // EF Core

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    /// <summary>The post's version when it was wrapped (the migration does not count it up): a revert needs it unchanged.</summary>
    public int PostVersion { get; private set; }
    /// <summary>The post's content references (<see cref="Link"/> list, JSON).</summary>
    public string ContentsJson { get; private set; } = "[]";
    public string DocumentJson { get; private set; } = "{}";
    public string? PublishedDocumentJson { get; private set; }
    public string? PublishedPinsJson { get; private set; }
    public string? Body { get; private set; }
    public string? PublishedBody { get; private set; }
    public string TranslationsJson { get; private set; } = "[]";
    public string? PublishedTranslationsJson { get; private set; }
    /// <summary>The contents the migration made (ids, JSON list): removed by the revert unless another post uses them.</summary>
    public string CreatedJson { get; private set; } = "[]";
    public DateTimeOffset MigratedAt { get; private set; }
    public DateTimeOffset? RevertedAt { get; private set; }

    /// <summary>One content reference as it was.</summary>
    public sealed record Link(Guid ContentId, int Order, bool Required, int? PinnedRevision, Guid? ParentId, bool InTray);

    public IReadOnlyList<Link> Contents => JsonSerializer.Deserialize<List<Link>>(ContentsJson, PostJson.Options) ?? [];
    public IReadOnlyList<Guid> Created => JsonSerializer.Deserialize<List<Guid>>(CreatedJson, PostJson.Options) ?? [];

    public static PostBodyBackup Of(Post post, DateTimeOffset now) => new()
    {
        TenantId = post.TenantId,
        PostId = post.Id,
        PostVersion = post.Version,
        ContentsJson = JsonSerializer.Serialize(
            post.Contents.Select(c => new Link(c.ContentId, c.Order, c.Required, c.PinnedRevision, c.ParentId, c.InTray)).ToList(), PostJson.Options),
        DocumentJson = post.DocumentJson,
        PublishedDocumentJson = post.PublishedDocumentJson,
        PublishedPinsJson = post.PublishedPinsJson,
        Body = post.Body,
        PublishedBody = post.PublishedBody,
        TranslationsJson = post.TranslationsJson,
        PublishedTranslationsJson = post.PublishedTranslationsJson,
        MigratedAt = now
    };

    /// <summary>The contents the migration made for the post.</summary>
    public void MadeContents(IEnumerable<Guid> ids) => CreatedJson = JsonSerializer.Serialize(ids.ToList(), PostJson.Options);

    public bool IsReverted => RevertedAt is not null;

    /// <summary>Puts the post back as it was (it must be unchanged since: <see cref="PostVersion"/>).</summary>
    public void Restore(Post post, DateTimeOffset now)
    {
        if (IsReverted) throw new DomainException(Texts.T("Post {0} was already reverted.", PostId));
        if (post.Id != PostId) throw new DomainException(Texts.T("This backup is of another post."));
        if (post.Version != PostVersion)
            throw new DomainException(Texts.T("Post {0} changed after the body migration (version {1}, wrapped at {2}).", PostId, post.Version, PostVersion));
        post.RestoreBeforeBody(Contents, DocumentJson, PublishedDocumentJson, PublishedPinsJson, Body ?? "", PublishedBody,
            TranslationsJson, PublishedTranslationsJson);
        RevertedAt = now;
    }
}
