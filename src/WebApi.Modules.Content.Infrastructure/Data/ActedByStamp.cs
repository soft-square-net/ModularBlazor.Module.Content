using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// While the request acts as someone (impersonation, platform 1.0.0-preview.12), every post and content history entry
/// it adds names the real person in <c>ActedBy</c>, next to the member in <c>Actor</c>: "Mona (by Ahmed)". It runs as
/// the save begins, after the domain event handlers, so the entries they add are stamped too. Nothing else changes:
/// the commands still act as the member, with the member's rights.
/// </summary>
internal sealed class ActedByStamp(IAccessScopes access) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null || !access.IsActing || access.ActorId is not { Length: > 0 } actor) return;
        foreach (var entry in context.ChangeTracker.Entries())
            if (entry.State == EntityState.Added && entry.Entity is PostEvent or ContentHistoryEntry)
                entry.Property(nameof(PostEvent.ActedBy)).CurrentValue = actor;
    }
}
