using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A public address a post's live version has or had: <c>/{prefix}/{slug}</c> in one culture. <see cref="Prefix"/> is all
/// but the last segment the kind's URL pattern made (<c>news</c>, or <c>news/2026/12/02</c> for dated news), and
/// <see cref="Slug"/> the last one (a slug, or the public id). Rows are added when a post is
/// published and are never removed: an address that stopped being live answers with a redirect to the post's current one,
/// or "gone" once the post is unpublished. A post published without slugs is addressed by its public id
/// (<see cref="NoCulture"/>).
/// </summary>
public sealed class PostAddress : EntityBase<int>
{
    /// <summary>The culture of the address a post without slugs has (BCP 47 "undetermined"; Oracle stores '' as NULL).</summary>
    public const string NoCulture = "und";

    private PostAddress() { } // EF Core

    internal PostAddress(string culture, string prefix, string slug, DateTimeOffset now)
    {
        Culture = culture;
        Prefix = prefix;
        Slug = slug;
        IsLive = true;
        Since = now;
    }

    public int PostId { get; private set; }
    public string Culture { get; private set; } = "";
    public string Prefix { get; private set; } = "";
    public string Slug { get; private set; } = "";
    /// <summary>The post's live version has this address now.</summary>
    public bool IsLive { get; private set; }
    /// <summary>When it last became live.</summary>
    public DateTimeOffset Since { get; private set; }
    /// <summary>When it last stopped being live; null while it is.</summary>
    public DateTimeOffset? RetiredAt { get; private set; }

    public string Path => $"/{Prefix}/{Slug}";

    internal bool Is(string culture, string prefix, string slug) =>
        string.Equals(Culture, culture, StringComparison.OrdinalIgnoreCase) && Prefix == prefix && Slug == slug;

    internal void Revive(DateTimeOffset now)
    {
        if (IsLive) return;
        IsLive = true;
        Since = now;
        RetiredAt = null;
    }

    internal void Retire(DateTimeOffset now)
    {
        if (!IsLive) return;
        IsLive = false;
        RetiredAt = now;
    }

    /// <summary>
    /// Who an address belongs to, of every row at it (the same prefix and slug): a live one before a retired one (a post
    /// that takes an old address gets it, and the earlier post's redirect from it ends), then one in the first of
    /// <paramref name="cultures"/>, then the one that held it last. Null when there is none.
    /// </summary>
    public static PostAddress? Holder(IEnumerable<PostAddress> rows, IReadOnlyList<string> cultures) =>
        rows.OrderByDescending(r => r.IsLive)
            .ThenBy(r => Rank(r.Culture, cultures))
            .ThenByDescending(r => r.RetiredAt ?? r.Since)
            .ThenByDescending(r => r.PostId)
            .FirstOrDefault();

    private static int Rank(string culture, IReadOnlyList<string> cultures)
    {
        for (var i = 0; i < cultures.Count; i++)
            if (string.Equals(cultures[i], culture, StringComparison.OrdinalIgnoreCase)) return i;
        return cultures.Count;
    }
}

/// <summary>A content of a published version, at the revision it went live with.</summary>
public sealed record PublishedPin(Guid ContentId, int Revision);

/// <summary>Why a post stopped being published.</summary>
public static class PostRemovalReasons
{
    /// <summary>The desk took it offline.</summary>
    public const string Unpublished = "unpublished";
    /// <summary>It had to come down (a legal or editorial takedown).</summary>
    public const string Takedown = "takedown";
    /// <summary>The post was deleted. Nothing deletes a post today; the value is reserved.</summary>
    public const string Deleted = "deleted";
}

/// <summary>What happened to a post's live version.</summary>
public enum PostLiveChange
{
    /// <summary>It went live: it had no live version.</summary>
    Published,
    /// <summary>A new version replaced the live one.</summary>
    Republished,
    /// <summary>A translation changed on the live version.</summary>
    Translations,
    /// <summary>The categories or the unit of a live post changed.</summary>
    Filing,
    /// <summary>The live version was taken down (<see cref="PostRemovalReasons"/>).</summary>
    Removed,
    /// <summary>A withdrawn file became a placeholder in the live version (MD3).</summary>
    AssetWithdrawn
}

/// <summary>
/// Raised by <see cref="Post"/> when what readers get changes, so that the same save tells others
/// (<c>content.post-published.v1</c>, <c>post-updated</c>, <c>post-unpublished</c>).
/// </summary>
/// <param name="Permalink">The canonical path the live version had before it was removed; null for the other changes.</param>
/// <param name="Pins">The contents of the live version (of the removed one, when it was removed).</param>
public sealed record PostLiveChanged(Post Post, PostLiveChange Change, int Version, string By, DateTimeOffset At,
    string? Reason = null, string? Permalink = null, IReadOnlyList<PublishedPin>? Pins = null,
    IReadOnlyList<string>? Languages = null) : IDomainEvent;
