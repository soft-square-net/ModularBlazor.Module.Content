namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>The ids of live Posts whose set time to be taken down has come, after this id, in id order.</summary>
public sealed class DueUnpublishIdsSpec : Specification<Post, int>
{
    public DueUnpublishIdsSpec(DateTimeOffset now, int afterId, int take) =>
        Query.Where(a => a.PublishedAt != null && a.UnpublishAt != null && a.UnpublishAt <= now && a.Id > afterId)
            .OrderBy(a => a.Id).Take(take).Select(a => a.Id);
}
