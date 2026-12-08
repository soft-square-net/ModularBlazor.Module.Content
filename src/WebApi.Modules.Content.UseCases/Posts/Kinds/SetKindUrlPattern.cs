using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

/// <summary>A kind's URL pattern as the tenant has it (<see cref="UrlPatterns"/>).</summary>
/// <param name="UrlPatternIsDefault">The tenant has not set it: it is the kind's default (news is dated).</param>
public sealed record PostKindUrlPatternDto(string Kind, string UrlPattern, bool UrlPatternIsDefault, string? UpdatedBy, DateTimeOffset? UpdatedAt);

/// <summary>
/// Sets a post kind's URL pattern in the tenant (content.manage for the whole tenant). A blank pattern goes back to the
/// kind's default. The pattern is checked (<see cref="UrlPatterns.Problem"/>): 400 with the reason when it is not one.
/// A changed pattern reaches a post when it is next published; until then its addresses stay, and afterwards its earlier
/// ones answer with a permanent redirect to the new one.
/// </summary>
public sealed record SetPostKindUrlPatternCommand(string Kind, string? UrlPattern) : ICommand<Result<PostKindUrlPatternDto>>;

public sealed class SetPostKindUrlPatternHandler(IContentStore store, PostAccess access, PostKindRules kinds)
    : ICommandHandler<SetPostKindUrlPatternCommand, Result<PostKindUrlPatternDto>>
{
    public async ValueTask<Result<PostKindUrlPatternDto>> Handle(SetPostKindUrlPatternCommand command, CancellationToken ct)
    {
        var allowed = await access.RequireTenantWideAsync(ContentPermissions.Manage,
            Texts.T("Setting a post kind's URL pattern needs content.manage for the whole tenant."), ct);
        if (!allowed.IsSuccess) return allowed.As<PostKindUrlPatternDto>();

        var key = PostKinds.Normalize(command.Kind);
        if (!PostKinds.IsKey(key))
            return Result<PostKindUrlPatternDto>.Invalid(new ValidationError("kind", Texts.T("'{0}' is not a post kind such as {1}.", command.Kind, PostKinds.News)));
        var reset = string.IsNullOrWhiteSpace(command.UrlPattern);
        if (!reset && UrlPatterns.Problem(command.UrlPattern) is { } problem)
            return Result<PostKindUrlPatternDto>.Invalid(new ValidationError("urlPattern", problem));

        var row = (await store.PostKindUrlsAsync(ct)).FirstOrDefault(r => r.Kind == key);
        if (reset)
        {
            if (row is not null) store.Remove(row);
        }
        else if (row is null) store.Add(row = PostKindUrl.Create(key, command.UrlPattern!, access.Me, access.Now));
        else row.Set(command.UrlPattern!, access.Me, access.Now);
        await store.SaveChangesAsync(ct);
        kinds.ForgetUrls();

        return reset || row is null
            ? new PostKindUrlPatternDto(key, UrlPatterns.DefaultFor(key), true, access.Me, access.Now)
            : new PostKindUrlPatternDto(key, row.Pattern, false, row.UpdatedBy, row.UpdatedAt);
    }
}
