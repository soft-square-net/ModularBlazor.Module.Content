namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>Scheduled Posts whose publish time has come (at most 100 per run).</summary>
public sealed class DueScheduledSpec : Specification<Post>
{
    public DueScheduledSpec(DateTimeOffset now) => Query
        // A schedule a killed run left is never due on its own: it must not take a place among the hundred.
        .Where(a => a.State == PostState.Scheduled && a.ScheduledFor <= now && !(a.ScheduledByRun && a.RunKilledAt != null))
        .Include(a => a.ContentLinks).Take(100);
}
