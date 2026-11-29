namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>
/// The ids of due scheduled Posts after this id, in id order: those with the URL prefix kept at scheduling
/// (<paramref name="withPrefix"/>), which the clock publishes, or those without one, which it can't. Asking for each on
/// its own keeps Posts that stay scheduled from filling the batches of those that can be published.
/// </summary>
public sealed class DuePostIdsSpec : Specification<Post, int>
{
    public DuePostIdsSpec(DateTimeOffset now, bool withPrefix, int afterId, int take) =>
        Query.Where(a => a.State == PostState.Scheduled && a.ScheduledFor <= now && (a.ScheduledUrlPrefix != null) == withPrefix
                && a.Id > afterId && !(a.ScheduledByRun && a.RunKilledAt != null))
            .OrderBy(a => a.Id).Take(take).Select(a => a.Id);
}
