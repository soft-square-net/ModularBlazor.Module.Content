using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Fields;

/// <summary>
/// One problem or warning of a field-version migration: where (a JSON Pointer into the spec, or into a migrated node),
/// what, and DynamicFields' issue code and arguments (<c>migration-*</c>) when it has them. <see cref="Subject"/> names
/// what it is about: a step's spec (<c>spec</c>), a sample (<c>post 12</c>, <c>content …</c>), or a migrated value.
/// </summary>
public sealed record FieldMigrationProblem(string Path, string Message, string? Code = null,
    IReadOnlyDictionary<string, string>? Args = null, string? Subject = null);

/// <summary>A version of a field stored in the tenant: how many posts (their root) and shared contents are made with it.</summary>
public sealed record FieldVersionUse(int Version, int Posts, int Contents);

/// <summary>
/// A field the tenant's posts or contents are made with (their top node: a post's kind, a content's field), the versions
/// stored, DynamicFields' newest published version (null when it could not be read), and whether values wait for a
/// migration (stored below the newest version). <see cref="LastRun"/> is the field's last migration run, if any.
/// </summary>
public sealed record FieldInUse(string Field, int? LatestVersion, IReadOnlyList<FieldVersionUse> Versions, bool Pending,
    FieldMigrationRunReport? LastRun);

/// <summary>
/// One published version of the field that carries a migration spec: its number, the version it starts from, how many
/// operations it has, whether it wraps children (<see cref="Wrap"/>: the body upgrade, done by the body migration, so
/// this run stops before it), DynamicFields' check of it, and the samples it was tried on.
/// </summary>
public sealed record FieldMigrationStepReport(int Version, int FromVersion, int Ops, bool Wrap, bool Valid, int Samples,
    IReadOnlyList<FieldMigrationProblem> Problems, IReadOnlyList<FieldMigrationProblem> Warnings);

/// <summary>
/// A dry run of a field's migration on this tenant: every step, checked by DynamicFields and tried on real values of the
/// tenant (up to 50 per step; values migrated by an earlier step are tried on the next one too). <see cref="Ok"/> when no
/// step's check failed and no sample has problems: only then does a run start. <see cref="Posts"/> and
/// <see cref="Contents"/>: how many stored top nodes are below <see cref="ToVersion"/>; <see cref="WaitingForBody"/> of
/// them start below a wrap step and wait for the body migration. <see cref="Steps"/> is empty when no published version
/// carries a spec (nothing to do).
/// </summary>
public sealed record FieldMigrationDryRunReport(string Field, int ToVersion, bool Ok, IReadOnlyList<FieldMigrationStepReport> Steps,
    int Posts, int Contents, int WaitingForBody);

/// <summary>
/// One run of a field's migration over the tenant: <see cref="State"/> is <c>running</c> (it stopped half way: start it
/// again to go on), <c>completed</c> or <c>stopped</c> (the dry run found problems: <see cref="DryRun"/> says which). The
/// counts are of what it went through and what it changed (a changed post got a revision of before and after; a changed
/// content a new revision). <see cref="Warnings"/>: the first ones (a value left where it was, a list cut, ...) of
/// <see cref="WarningCount"/>.
/// </summary>
public sealed record FieldMigrationRunReport(int Id, string Field, int ToVersion, string State, string StartedBy, DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt, string? Reason, int PostsScanned, int PostsChanged, int ContentsScanned, int ContentsChanged, int WarningCount,
    IReadOnlyList<FieldMigrationProblem> Warnings, FieldMigrationDryRunReport? DryRun);

/// <summary>Field-version migrations over the current tenant (Infrastructure: its database and DynamicFields' API).</summary>
public interface IFieldMigrations
{
    Task<IReadOnlyList<FieldInUse>> ListAsync(CancellationToken ct);
    /// <summary>The field's dry run; null when the tenant stores nothing of it.</summary>
    Task<FieldMigrationDryRunReport?> DryRunAsync(string field, CancellationToken ct);
    /// <summary>Runs the field's migration (a dry run first; it stops on problems); null when the tenant stores nothing of it.</summary>
    Task<FieldMigrationRunReport?> RunAsync(string field, string actor, CancellationToken ct);
}

/// <summary>The fields the tenant's values are made with, and which of them wait for a migration (content.manage, tenant-wide).</summary>
public sealed record ListFieldMigrationsQuery : IQuery<Result<IReadOnlyList<FieldInUse>>>;

public sealed class ListFieldMigrationsHandler(IFieldMigrations migrations, PostAccess access)
    : IQueryHandler<ListFieldMigrationsQuery, Result<IReadOnlyList<FieldInUse>>>
{
    public async ValueTask<Result<IReadOnlyList<FieldInUse>>> Handle(ListFieldMigrationsQuery query, CancellationToken ct)
    {
        var allowed = await FieldMigrationAccess.RequireAsync(access, ct);
        if (!allowed.IsSuccess) return allowed.As<IReadOnlyList<FieldInUse>>();
        return Result<IReadOnlyList<FieldInUse>>.Success(await migrations.ListAsync(ct));
    }
}

/// <summary>A dry run of a field's migration on the tenant's values (content.manage, tenant-wide). Nothing is stored.</summary>
public sealed record DryRunFieldMigrationQuery(string Field) : IQuery<Result<FieldMigrationDryRunReport>>;

public sealed class DryRunFieldMigrationHandler(IFieldMigrations migrations, PostAccess access)
    : IQueryHandler<DryRunFieldMigrationQuery, Result<FieldMigrationDryRunReport>>
{
    public async ValueTask<Result<FieldMigrationDryRunReport>> Handle(DryRunFieldMigrationQuery query, CancellationToken ct)
    {
        var allowed = await FieldMigrationAccess.RequireAsync(access, ct);
        if (!allowed.IsSuccess) return allowed.As<FieldMigrationDryRunReport>();
        return await FieldMigrationAccess.CallAsync(async () => await migrations.DryRunAsync(query.Field, ct), query.Field);
    }
}

/// <summary>
/// Moves the tenant's values of a field to its newest version (content.manage, tenant-wide): a dry run first, which stops
/// the run on any problem; then every shared content and every post, a batch per save. Started again, it goes on where a
/// run of the same migration stopped; run after it completed, it changes nothing.
/// </summary>
public sealed record RunFieldMigrationCommand(string Field) : ICommand<Result<FieldMigrationRunReport>>;

public sealed class RunFieldMigrationHandler(IFieldMigrations migrations, PostAccess access)
    : ICommandHandler<RunFieldMigrationCommand, Result<FieldMigrationRunReport>>
{
    public async ValueTask<Result<FieldMigrationRunReport>> Handle(RunFieldMigrationCommand command, CancellationToken ct)
    {
        var allowed = await FieldMigrationAccess.RequireAsync(access, ct);
        if (!allowed.IsSuccess) return allowed.As<FieldMigrationRunReport>();
        return await FieldMigrationAccess.CallAsync(async () => await migrations.RunAsync(command.Field, access.Me, ct), command.Field);
    }
}

internal static class FieldMigrationAccess
{
    public static Task<Result> RequireAsync(PostAccess access, CancellationToken ct) =>
        access.RequireTenantWideAsync(ContentPermissions.Manage, Texts.T("Field migrations need content.manage for the whole tenant."), ct);

    public static async Task<Result<T>> CallAsync<T>(Func<Task<T?>> call, string field) where T : class
    {
        try
        {
            return await call() is { } value
                ? Result<T>.Success(value)
                : Result<T>.NotFound(Texts.T("No post or content of this tenant is made with field '{0}'.", field));
        }
        catch (PostKindCatalogUnavailableException e)
        {
            return Result<T>.Unavailable(Texts.T("The field's versions could not be read from DynamicFields: {0}", e.Message));
        }
    }
}
