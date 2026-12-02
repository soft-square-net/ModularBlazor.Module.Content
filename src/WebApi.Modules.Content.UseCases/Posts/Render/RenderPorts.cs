using soft.square.net.DynamicFields.Rendering.Host;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// The ids a post's values name, by where they are looked up: Storage files (<see cref="Assets"/>), Keywords concepts,
/// Taxonomies terms and members (User values).
/// </summary>
public sealed record RenderLookupNeeds(
    IReadOnlySet<string> Assets,
    IReadOnlySet<string> Keywords,
    IReadOnlySet<string> Terms,
    IReadOnlySet<string> Users)
{
    public bool IsEmpty => Assets.Count == 0 && Keywords.Count == 0 && Terms.Count == 0 && Users.Count == 0;
}

/// <summary>
/// What the renderer needs that DynamicFields doesn't know (the library's host contract): image and file information from
/// Storage, the names (and pages) of keywords and terms, the public names of members, and the public origin Storage's
/// paths are under (<see cref="RenderSources.AssetOrigin"/>). Implemented over the gateway (Infrastructure). Anything that
/// fails is left out: the page renders without it.
/// </summary>
public interface IRenderLookups
{
    /// <param name="anonymous">
    /// The reader is not signed in (a public render): only public files, and no member names (the platform gives them
    /// to members of the tenant only).
    /// </param>
    Task<RenderSources> SourcesAsync(RenderLookupNeeds needs, string culture, bool anonymous, CancellationToken ct);
}
