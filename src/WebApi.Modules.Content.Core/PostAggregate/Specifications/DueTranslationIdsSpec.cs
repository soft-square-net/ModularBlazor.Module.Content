namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

/// <summary>
/// The ids of published Posts after this id that carry a translation with a release time (an embargo), in id order. The
/// clock looks at each: whether the time has come is the Post's to say. A translation with no time writes
/// <c>"releaseAt":null</c>, so only a quote after the colon is a time.
/// </summary>
public sealed class DueTranslationIdsSpec : Specification<Post, int>
{
    public DueTranslationIdsSpec(int afterId, int take) =>
        Query.Where(a => a.State == PostState.Published && a.Id > afterId && a.TranslationsJson.Contains("\"releaseAt\":\""))
            .OrderBy(a => a.Id).Take(take).Select(a => a.Id);
}
