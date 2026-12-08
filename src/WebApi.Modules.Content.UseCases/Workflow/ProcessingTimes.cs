using soft.square.net.WebApi.Modules.Content.Core;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

/// <summary>A section's own processing time on a press.</summary>
public sealed record SectionProcessingTimeDto(Guid UnitId, int Minutes);

/// <summary>A press's processing time (null: the system default) and its sections' own.</summary>
public sealed record ProcessingTimesDto(string PressId, int? PressMinutes, IReadOnlyList<SectionProcessingTimeDto> Sections);

/// <summary>
/// How long a task gets: <see cref="Source"/> says whose time it is (<c>section</c>, <c>press</c> or <c>system</c>).
/// </summary>
public sealed record ResolvedProcessingTime(string PressId, Guid? UnitId, int Minutes, string Source);

public sealed record GetProcessingTimesQuery(string PressId) : IQuery<Result<ProcessingTimesDto>>;

public sealed class GetProcessingTimesHandler(IReadRepository<Press> presses, IContentStore store)
    : IQueryHandler<GetProcessingTimesQuery, Result<ProcessingTimesDto>>
{
    public async ValueTask<Result<ProcessingTimesDto>> Handle(GetProcessingTimesQuery query, CancellationToken ct)
    {
        if (await presses.GetByIdAsync(query.PressId, ct) is not { } press)
            return Result<ProcessingTimesDto>.NotFound(Texts.T("Press '{0}' was not found.", query.PressId));
        var sections = await store.SectionTimesAsync(press.Id, ct);
        return new ProcessingTimesDto(press.Id, press.ProcessingMinutes,
            [.. sections.OrderBy(s => s.UnitId).Select(s => new SectionProcessingTimeDto(s.UnitId, s.Minutes))]);
    }
}

/// <summary>Set or clear the press's processing time (<c>content.manage</c> on the press).</summary>
public sealed record SetPressProcessingTimeCommand(string PressId, int? Minutes) : ICommand<Result>;

public sealed class SetPressProcessingTimeHandler(IRepository<Press> presses, PostAccess access)
    : ICommandHandler<SetPressProcessingTimeCommand, Result>
{
    public async ValueTask<Result> Handle(SetPressProcessingTimeCommand command, CancellationToken ct)
    {
        var may = await access.RequireAsync(ContentPermissions.Manage, [AccessScope.Press(command.PressId)], "set this press's processing time", ct);
        if (!may.IsSuccess) return may;
        if (command.Minutes is < 1 or > ProcessingTimeRules.MaxMinutes) return Result.Invalid(new ValidationError(ProcessingTimeMessages.Range));
        if (await presses.GetByIdAsync(command.PressId, ct) is not { } press) return Result.NotFound(Texts.T("Press '{0}' was not found.", command.PressId));
        press.SetProcessingMinutes(command.Minutes);
        await presses.UpdateAsync(press, ct);
        return Result.Success();
    }
}

/// <summary>
/// Set or clear a section's own processing time on a press: the unit's manager (<c>org.units.manage</c> on the unit or one
/// above it, which Organization gives to managers).
/// </summary>
public sealed record SetSectionProcessingTimeCommand(string PressId, Guid UnitId, int? Minutes) : ICommand<Result>;

public sealed class SetSectionProcessingTimeHandler(IReadRepository<Press> presses, IContentStore store, PostAccess access, IUnitLookup units)
    : ICommandHandler<SetSectionProcessingTimeCommand, Result>
{
    public async ValueTask<Result> Handle(SetSectionProcessingTimeCommand command, CancellationToken ct)
    {
        if (command.Minutes is < 1 or > ProcessingTimeRules.MaxMinutes) return Result.Invalid(new ValidationError(ProcessingTimeMessages.Range));
        var unit = await units.FindAsync(command.UnitId, ct);
        if (unit is null) return Result.NotFound(Texts.T("Unit {0} was not found.", command.UnitId));
        var may = await access.RequireAsync(UnitManagers.Permission, [.. UnitPathRules.Scopes(unit.Path)], "set this section's processing time", ct);
        if (!may.IsSuccess) return may;
        if (await presses.GetByIdAsync(command.PressId, ct) is not { } press) return Result.NotFound(Texts.T("Press '{0}' was not found.", command.PressId));
        var current = (await store.SectionTimesAsync(press.Id, ct)).FirstOrDefault(s => s.UnitId == command.UnitId);
        if (command.Minutes is not { } minutes)
        {
            if (current is not null) store.Remove(current);
        }
        else if (current is null) store.Add(SectionProcessingTime.Create(press.Id, command.UnitId, minutes, access.Me, access.Now));
        else current.Set(minutes, access.Me, access.Now);
        await store.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class ProcessingTimeMessages
{
    public static string Range => Core.Texts.T("A processing time is between 1 and {0} minutes.", ProcessingTimeRules.MaxMinutes);
}

/// <summary>
/// The time a task of a press (and section) gets: the section's own on that press, else the press's, else the system default
/// (<c>Content:Processing:Default</c>). The workflow turns it into a deadline.
/// </summary>
public sealed record ResolveProcessingTimeQuery(string PressId, Guid? UnitId) : IQuery<Result<ResolvedProcessingTime>>;

public sealed class ResolveProcessingTimeHandler(IReadRepository<Press> presses, IContentStore store, IOptions<ContentOptions> options)
    : IQueryHandler<ResolveProcessingTimeQuery, Result<ResolvedProcessingTime>>
{
    public async ValueTask<Result<ResolvedProcessingTime>> Handle(ResolveProcessingTimeQuery query, CancellationToken ct)
    {
        if (await presses.GetByIdAsync(query.PressId, ct) is not { } press)
            return Result<ResolvedProcessingTime>.NotFound(Texts.T("Press '{0}' was not found.", query.PressId));
        if (query.UnitId is { } unit
            && (await store.SectionTimesAsync(press.Id, ct)).FirstOrDefault(s => s.UnitId == unit) is { } own)
            return new ResolvedProcessingTime(press.Id, unit, own.Minutes, "section");
        if (press.ProcessingMinutes is { } minutes) return new ResolvedProcessingTime(press.Id, query.UnitId, minutes, "press");
        var fallback = (int)Math.Clamp(options.Value.Processing.Default.TotalMinutes, 1, ProcessingTimeRules.MaxMinutes);
        return new ResolvedProcessingTime(press.Id, query.UnitId, fallback, "system");
    }
}
