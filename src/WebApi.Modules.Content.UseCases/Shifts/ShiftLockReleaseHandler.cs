using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Shifts;

/// <summary>What Content reads of <c>shifts.checked-out.v1</c>. Copied here: Shifts is optional and no type is shared.</summary>
public sealed record ShiftCheckOut(Guid? UnitId, string? UserId);

/// <summary>What Content reads of <c>shifts.ended.v1</c>.</summary>
public sealed record ShiftEnd(EndedShift? Shift);

public sealed record EndedShift(Guid? UnitId, IReadOnlyList<EndedShiftMember>? Members);

public sealed record EndedShiftMember(string? UserId);

/// <summary>
/// Whoever checks out, or whose shift ends, gives up their locks on the contents of that shift's unit (and below), and on
/// contents of no unit; a shift of no unit gives up all of them. Runs in the platform's inbox transaction, so it never saves.
/// </summary>
public sealed class ShiftLockReleaseHandler(IContentStore store, TimeProvider clock) : IIntegrationEventHandler
{
    public const string CheckedOut = "shifts.checked-out.v1";
    public const string Ended = "shifts.ended.v1";

    public static IReadOnlyList<string> Types { get; } = [CheckedOut, Ended];

    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Type == CheckedOut)
        {
            var data = envelope.DataAs<ShiftCheckOut>();
            await ReleaseAsync(data.UserId, data.UnitId, "checked out", ct);
            return;
        }
        var shift = envelope.DataAs<ShiftEnd>().Shift;
        foreach (var member in shift?.Members ?? [])
            await ReleaseAsync(member.UserId, shift!.UnitId, "the shift ended", ct);
    }

    private async Task ReleaseAsync(string? userId, Guid? unitId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        var unit = unitId is { } id ? $"/{id:N}" : null;
        foreach (var content in await store.LockedByAsync(userId, ct))
            if (unit is null || content.UnitPath is null || content.UnitPath.Contains(unit, StringComparison.OrdinalIgnoreCase))
                content.ReleaseLock("system", reason, clock.GetUtcNow());
    }
}
