using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.PreviewLink;

/// <summary>The secret of a preview link: 24 random bytes in hex, kept only as a hash.</summary>
public static class PreviewTokens
{
    public static string New() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>A secret as the links make them; anything else cannot be one, so it is not looked up.</summary>
    public static bool Looks(string? token) => token is { Length: 48 } && token.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}

/// <summary>A new preview link: its address (on the site when Content knows it, else the path), its secret, and when it ends. Shown once.</summary>
public sealed record PreviewLinkMade(string Url, string Token, DateTimeOffset ExpiresAt, PostDetail Post);

/// <summary>
/// Makes (or replaces) the post's preview link: anyone who holds it sees the working copy until it ends, 72 hours by default
/// and 14 days at most. For callers who see the post. It is a note on the post: its version does not change.
/// </summary>
public sealed record CreatePreviewLinkCommand(int Id, int Version, int? Hours) : ICommand<Result<PreviewLinkMade>>;

public sealed class CreatePreviewLinkHandler(PostChanges changes, PostAccess access, PostDetails details, IOptions<ContentOptions> options)
    : ICommandHandler<CreatePreviewLinkCommand, Result<PreviewLinkMade>>
{
    public const int DefaultHours = 72;

    public async ValueTask<Result<PreviewLinkMade>> Handle(CreatePreviewLinkCommand command, CancellationToken ct)
    {
        var hours = command.Hours ?? DefaultHours;
        if (hours < 1 || hours > (int)Post.MaxPreviewLife.TotalHours)
            return Result<PreviewLinkMade>.Invalid(new ValidationError(nameof(command.Hours), Texts.T("A preview link lasts from 1 hour to 14 days.")));
        var token = PreviewTokens.New();
        var expires = access.Now.AddHours(hours);
        var made = await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            if (!await details.SeesAsync(post, ct)) return Result.NotFound(Texts.T("Post {0} was not found.", command.Id));
            post.CreatePreviewLink(access.Me, PreviewTokens.Hash(token), expires, access.Now);
            return Result.Success();
        }, ct);
        if (!made.IsSuccess) return made.As<PreviewLinkMade>();
        var path = "/preview/" + token;
        var site = options.Value.Render.SiteBaseUrl.TrimEnd('/');
        return new PreviewLinkMade(site.Length > 0 ? site + path : path, token, expires, made.Value);
    }
}

/// <summary>Ends the post's preview link now. Nothing happens when it has none.</summary>
public sealed record RevokePreviewLinkCommand(int Id, int Version) : ICommand<Result<PostDetail>>;

public sealed class RevokePreviewLinkHandler(PostChanges changes, PostAccess access, PostDetails details) : ICommandHandler<RevokePreviewLinkCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(RevokePreviewLinkCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            if (!await details.SeesAsync(post, ct)) return Result.NotFound(Texts.T("Post {0} was not found.", command.Id));
            post.RevokePreviewLink(access.Me, access.Now);
            return Result.Success();
        }, ct);
}

/// <summary>
/// The page of a preview link, for anyone who holds it: the post's working copy through its displays, until the link ends.
/// A secret that is unknown, ended or revoked is "not found", whatever the reason.
/// </summary>
public sealed record RenderPreviewQuery(string Token, string? Display = null, string? Device = null, string? Culture = null) : IQuery<Result<RenderedPost>>;

public sealed class RenderPreviewHandler(IReadRepository<Post> reader, PostRendering rendering, TimeProvider clock) : IQueryHandler<RenderPreviewQuery, Result<RenderedPost>>
{
    public async ValueTask<Result<RenderedPost>> Handle(RenderPreviewQuery query, CancellationToken ct)
    {
        var notFound = Result<RenderedPost>.NotFound(Texts.T("This preview link does not work: it may have ended."));
        if (!PreviewTokens.Looks(query.Token)) return notFound;
        var found = await reader.FirstOrDefaultAsync(new PostByPreviewTokenSpec(PreviewTokens.Hash(query.Token), clock.GetUtcNow()), ct);
        if (found is null) return notFound;
        // The page needs the whole post (its contents), as the working render of the post page does.
        var post = await reader.FirstOrDefaultAsync(new PostWithContentsReadSpec(found.Id), ct);
        return post is null ? notFound : await rendering.PreviewAsync(post, new PostRenderAsk(query.Display, query.Device, query.Culture), ct);
    }
}
