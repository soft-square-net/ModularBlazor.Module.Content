using soft.square.net.WebApi.Modules.Content.Core;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// A post's page rendered through its displays, for a signed-in caller who may see the post (its owner, its assignee,
/// or anyone with a content permission on its scopes, as for the post itself; otherwise not found): the working copy and its
/// translations, drafts included (the post page's preview). <c>display</c> defaults to <c>full</c>, <c>device</c> to the
/// default tree, <c>culture</c> to the post's own language. <c>displays</c> is <c>published</c> (the default: what readers
/// get) or <c>draft</c>: the display drafts, for the studio's check of a design change before it is published; only for
/// callers who may edit the post now (otherwise forbidden), and never cached.
/// </summary>
public sealed record RenderPostQuery(int Id, string? Display = null, string? Device = null, string? Culture = null, string? Displays = null)
    : IQuery<Result<RenderedPost>>;

public sealed class RenderPostHandler(IReadRepository<Post> reader, PostDetails details, PostEditors editors, PostRendering rendering)
    : IQueryHandler<RenderPostQuery, Result<RenderedPost>>
{
    public static string DraftsForEditors => Core.Texts.T("Rendering with the display drafts is for those who may edit the post now.");

    public async ValueTask<Result<RenderedPost>> Handle(RenderPostQuery query, CancellationToken ct)
    {
        // The same check as the post's own page; a post the caller may not see is "not found", never "forbidden".
        var post = await reader.FirstOrDefaultAsync(new PostWithContentsReadSpec(query.Id), ct);
        if (post is null || !await details.SeesAsync(post, ct)) return Result<RenderedPost>.NotFound(Texts.T("Post {0} was not found.", query.Id));
        if (RenderDisplays.Drafts(query.Displays) is not { } drafts)
            return Result<RenderedPost>.Invalid(new ValidationError(nameof(query.Displays), Texts.T("The displays are published or draft.")));
        // The drafts show a design nobody published yet: for those who work on the post, not for everyone who sees it.
        if (drafts && !(await editors.RequireEditAsync(post, ct)).IsSuccess) return Result<RenderedPost>.Forbidden(DraftsForEditors);
        return await rendering.WorkingAsync(post, new PostRenderAsk(query.Display, query.Device, query.Culture), ct, drafts);
    }
}

/// <summary>
/// A published post's page by its permanent id (<c>{publicId}</c> or <c>legacy-{id}</c>), for anyone: only the live
/// snapshot and its published translations, never the working copy or a translation that is not live.
/// </summary>
public sealed record RenderPublishedPostQuery(string PublicId, string? Display = null, string? Device = null, string? Culture = null)
    : IQuery<Result<RenderedPost>>;

public sealed class RenderPublishedPostHandler(IReadRepository<Post> reader, IAccessScopes access, PostRendering rendering)
    : IQueryHandler<RenderPublishedPostQuery, Result<RenderedPost>>
{
    private const string Legacy = "legacy-";

    public async ValueTask<Result<RenderedPost>> Handle(RenderPublishedPostQuery query, CancellationToken ct)
    {
        var publicId = query.PublicId;
        var post = publicId.StartsWith(Legacy, StringComparison.Ordinal) && int.TryParse(publicId.AsSpan(Legacy.Length), out var legacyId)
            ? await reader.FirstOrDefaultAsync(new PublishedPostByLegacyIdSpec(legacyId), ct)
            : await reader.FirstOrDefaultAsync(new PublishedPostByPublicIdSpec(publicId), ct);
        if (post?.PublishedAt is null) return Result<RenderedPost>.NotFound(Texts.T("Published Post was not found."));
        return await rendering.PublishedAsync(post, new PostRenderAsk(query.Display, query.Device, query.Culture),
            anonymous: string.IsNullOrEmpty(access.UserId), ct);
    }
}

/// <summary>
/// <c>dynamicfields.display-published.v1</c> (DynamicFields' <c>DisplayPublication</c>, copied: no type is shared between
/// modules): a display of a field was published or removed. Content drops the rendered pages that field is part of and
/// the resolved displays it holds for it, so the next render resolves again.
/// </summary>
public sealed record DisplayPublication(string Field, string Display, int Revision, string? Fits, bool Removed, DateTimeOffset At);

public sealed class DisplayPublishedHandler(PostRenderCache cache, ILogger<DisplayPublishedHandler> log) : IIntegrationEventHandler
{
    public const string Type = "dynamicfields.display-published.v1";

    public Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        var published = envelope.DataAs<DisplayPublication>();
        if (string.IsNullOrWhiteSpace(published.Field)) return Task.CompletedTask;
        HttpRenderCatalogSource.Forget(envelope.TenantId, published.Field);
        var dropped = cache.Forget(envelope.TenantId, published.Field);
        log.LogInformation("Display {Display} of {Field} revision {Revision} {What}: {Count} rendered pages dropped", published.Display,
            published.Field, published.Revision, published.Removed ? "removed" : "published", dropped);
        return Task.CompletedTask;
    }
}
