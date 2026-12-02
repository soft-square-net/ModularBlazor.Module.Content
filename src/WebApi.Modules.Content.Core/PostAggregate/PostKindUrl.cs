namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A post kind's own URL pattern in the tenant (<see cref="UrlPatterns"/>). The kind itself is DynamicFields' root post
/// field, which knows only the static URL prefix; how a post's address is made from it is Content's, so the pattern is
/// kept here, one row per kind. A kind without a row has <see cref="UrlPatterns.DefaultFor"/>: news is dated, every other
/// kind is <c>{urlPrefix}/{slug}</c>. A changed pattern reaches a post when it is next published, like a changed prefix.
/// </summary>
public sealed class PostKindUrl : AggregateRoot<int>, ITenantOwned
{
    private PostKindUrl() { } // EF Core

    public string TenantId { get; set; } = "";
    /// <summary>The kind: a DynamicFields root post field key.</summary>
    public string Kind { get; private set; } = "";
    /// <summary>The pattern, normalized (no slash at either end).</summary>
    public string Pattern { get; private set; } = UrlPatterns.Default;
    public string UpdatedBy { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public static PostKindUrl Create(string kind, string pattern, string by, DateTimeOffset now)
    {
        var row = new PostKindUrl { Kind = PostKinds.Require(kind) };
        row.Set(pattern, by, now);
        return row;
    }

    /// <summary>Sets the pattern; a domain error when it is not one.</summary>
    public void Set(string pattern, string by, DateTimeOffset now)
    {
        Pattern = UrlPatterns.Require(pattern);
        UpdatedBy = by;
        UpdatedAt = now;
        Version++;
    }
}
