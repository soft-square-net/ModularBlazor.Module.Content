using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Body;

/// <summary>
/// What a run of the body migration did (or, as a dry run, would do): how many posts it wrapped (or reverted), how many
/// it left (no body needed: already wrapped, a legacy post; for a revert: changed since), and their ids. <c>LeftPosts</c> of
/// a migration are the posts it could not wrap because their kind has no version with the body yet.
/// </summary>
public sealed record BodyMigrationReport(bool DryRun, int Changed, int Left, IReadOnlyList<int> Posts, IReadOnlyList<int> LeftPosts);

/// <summary>The body migration over the current tenant (Infrastructure: <c>BodyMigrationRunner</c> on its database).</summary>
public interface IBodyMigration
{
    Task<BodyMigrationReport> MigrateAsync(bool dryRun, CancellationToken ct);
    Task<BodyMigrationReport> RevertAsync(CancellationToken ct);
}

/// <summary>
/// Wraps the tenant's posts into one body each (<c>BodyMigration</c>): content.manage for the whole tenant. Run it once the
/// tenant's post kinds allow <c>block.body</c>; a dry run lists the posts it would wrap. Running it again wraps only posts
/// it never wrapped.
/// </summary>
public sealed record MigratePostBodiesCommand(bool DryRun) : ICommand<Result<BodyMigrationReport>>;

public sealed class MigratePostBodiesHandler(IBodyMigration migration, PostAccess access) : ICommandHandler<MigratePostBodiesCommand, Result<BodyMigrationReport>>
{
    public async ValueTask<Result<BodyMigrationReport>> Handle(MigratePostBodiesCommand command, CancellationToken ct)
    {
        var allowed = await access.RequireTenantWideAsync(ContentPermissions.Manage,
            Texts.T("The body migration needs content.manage for the whole tenant."), ct);
        if (!allowed.IsSuccess) return allowed.As<BodyMigrationReport>();
        try
        {
            return await migration.MigrateAsync(command.DryRun, ct);
        }
        catch (PostKindCatalogUnavailableException e)
        {
            return Result<BodyMigrationReport>.Unavailable(Texts.T("The post kinds could not be read from DynamicFields: {0}", e.Message));
        }
    }
}

/// <summary>
/// Puts the wrapped posts back as they were (content.manage for the whole tenant), from the backups; a post changed since
/// it was wrapped stays wrapped and is listed.
/// </summary>
public sealed record RevertPostBodiesCommand : ICommand<Result<BodyMigrationReport>>;

public sealed class RevertPostBodiesHandler(IBodyMigration migration, PostAccess access) : ICommandHandler<RevertPostBodiesCommand, Result<BodyMigrationReport>>
{
    public async ValueTask<Result<BodyMigrationReport>> Handle(RevertPostBodiesCommand command, CancellationToken ct)
    {
        var allowed = await access.RequireTenantWideAsync(ContentPermissions.Manage,
            Texts.T("Reverting the body migration needs content.manage for the whole tenant."), ct);
        if (!allowed.IsSuccess) return allowed.As<BodyMigrationReport>();
        return await migration.RevertAsync(ct);
    }
}
