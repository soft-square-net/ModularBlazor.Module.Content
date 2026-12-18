using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

/// <summary>A post kind's content type settings as the tenant has them (<see cref="PostKindSettings"/>).</summary>
public sealed record PostKindSettingsDto(string Kind, bool ListPage, IReadOnlyDictionary<string, string> Names, string UrlPrefix,
    IReadOnlyList<string> PressIds, string UpdatedBy, DateTimeOffset UpdatedAt)
{
    internal static PostKindSettingsDto Of(PostKindSettings row) =>
        new(row.Kind, row.ListPage, row.Names, row.UrlPrefix, row.PressIds, row.UpdatedBy, row.UpdatedAt);
}

/// <summary>A post kind with a list page, as readers' sites need it.</summary>
public sealed record PublicPostKind(string Key, string UrlPrefix, IReadOnlyDictionary<string, string> Names);

/// <summary>
/// The stored settings, by kind: of published kinds and of those no longer published (so they can still be changed). Any
/// signed-in user reads them: the new post form offers each press its own types.
/// </summary>
public sealed record ListPostKindSettingsQuery : IQuery<Result<IReadOnlyList<PostKindSettingsDto>>>;

public sealed class ListPostKindSettingsHandler(IContentStore store, PostAccess access)
    : IQueryHandler<ListPostKindSettingsQuery, Result<IReadOnlyList<PostKindSettingsDto>>>
{
    public async ValueTask<Result<IReadOnlyList<PostKindSettingsDto>>> Handle(ListPostKindSettingsQuery query, CancellationToken ct)
    {
        _ = access.Me;
        return (await store.PostKindSettingsAsync(ct)).Select(PostKindSettingsDto.Of).ToArray();
    }
}

/// <summary>The kinds that have a list page (anonymous).</summary>
public sealed record ListPublicPostKindsQuery : IQuery<Result<IReadOnlyList<PublicPostKind>>>;

public sealed class ListPublicPostKindsHandler(IContentStore store)
    : IQueryHandler<ListPublicPostKindsQuery, Result<IReadOnlyList<PublicPostKind>>>
{
    public async ValueTask<Result<IReadOnlyList<PublicPostKind>>> Handle(ListPublicPostKindsQuery query, CancellationToken ct) =>
        (await store.PostKindSettingsAsync(ct)).Where(s => s.ListPage && s.UrlPrefix.Length > 0)
            .Select(s => new PublicPostKind(s.Kind, s.UrlPrefix, s.Names)).ToArray();
}

/// <summary>
/// Sets a post kind's content type settings in the tenant (content.manage for the whole tenant). The URL prefix is not
/// given: it is copied from the kind's DynamicFields field, so saving again follows a changed prefix. A list page needs the
/// kind to be published; a kind that is not any more keeps the prefix it had. 503 when DynamicFields cannot answer.
/// </summary>
public sealed record SetPostKindSettingsCommand(string Kind, bool ListPage, IReadOnlyDictionary<string, string>? Names,
    IReadOnlyList<string>? PressIds) : ICommand<Result<PostKindSettingsDto>>;

public sealed class SetPostKindSettingsHandler(IContentStore store, PostAccess access, PostKindRules kinds, IReadRepository<Press> presses)
    : ICommandHandler<SetPostKindSettingsCommand, Result<PostKindSettingsDto>>
{
    public async ValueTask<Result<PostKindSettingsDto>> Handle(SetPostKindSettingsCommand command, CancellationToken ct)
    {
        var allowed = await access.RequireTenantWideAsync(ContentPermissions.Manage,
            Texts.T("Setting a content type needs content.manage for the whole tenant."), ct);
        if (!allowed.IsSuccess) return allowed.As<PostKindSettingsDto>();

        var key = PostKinds.Normalize(command.Kind);
        if (!PostKinds.IsKey(key))
            return Result<PostKindSettingsDto>.Invalid(new ValidationError("kind", Texts.T("'{0}' is not a post kind such as {1}.", command.Kind, PostKinds.News)));

        var published = await kinds.ListAsync(ct);
        if (!published.IsSuccess) return published.As<PostKindSettingsDto>();
        var kind = published.Value.FirstOrDefault(k => k.Key == key);

        var row = (await store.PostKindSettingsAsync(ct)).FirstOrDefault(r => r.Kind == key);
        if (kind is null && (row is null || command.ListPage))
            return Result<PostKindSettingsDto>.Invalid(new ValidationError("kind",
                Texts.T("'{0}' is not a published DynamicFields root post field. Publish that field (with its URL prefix) first, or choose another kind.", key)));

        var wanted = (command.PressIds ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count > 0)
        {
            var known = (await presses.ListAsync(ct)).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            if (wanted.FirstOrDefault(p => !known.Contains(p)) is { } unknown)
                return Result<PostKindSettingsDto>.Invalid(new ValidationError("pressIds", Texts.T("Unknown press '{0}'.", unknown)));
        }

        var added = row is null;
        row ??= PostKindSettings.Create(key);
        try
        {
            row.Set(command.ListPage, command.Names, kind?.UrlPrefix ?? row.UrlPrefix, wanted, access.Me, access.Now);
        }
        catch (DomainException e)
        {
            return Result<PostKindSettingsDto>.Invalid(new ValidationError("settings", e.Message));
        }
        if (added) store.Add(row);
        await store.SaveChangesAsync(ct);
        return PostKindSettingsDto.Of(row);
    }
}
