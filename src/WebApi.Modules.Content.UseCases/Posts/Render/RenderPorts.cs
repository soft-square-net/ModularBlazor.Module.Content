using soft.square.net.DynamicFields.Rendering.Host;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

/// <summary>
/// The ids a post's values name, by where they are looked up: Storage files (<see cref="Assets"/>), Keywords concepts,
/// Taxonomies terms, members (User values) and bylines written as text (<see cref="Authors"/>).
/// </summary>
public sealed record RenderLookupNeeds(
    IReadOnlySet<string> Assets,
    IReadOnlySet<string> Keywords,
    IReadOnlySet<string> Terms,
    IReadOnlySet<string> Users)
{
    /// <summary>Bylines written as text (an <c>author</c> value of kind Text), by the name as written.</summary>
    public IReadOnlySet<string> Authors { get; init; } = new HashSet<string>();

    /// <summary>
    /// The file versions a live post pins (MD2), by file id: Storage is asked for these (<c>?fileVersion=</c>), so the page
    /// keeps showing what went live while Storage keeps them (a hold); a file without one is its current version.
    /// </summary>
    public IReadOnlyDictionary<string, int> Versions { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// The addresses Embed values hold (DF research #19), as stored: DynamicFields' <c>GET /embeds/preview</c> gives each
    /// one's oEmbed text for the consent placeholder, and <c>GET /embeds/settings</c> the providers the tenant allows.
    /// </summary>
    public IReadOnlySet<string> Embeds { get; init; } = new HashSet<string>();

    public bool IsEmpty => Assets.Count == 0 && Keywords.Count == 0 && Terms.Count == 0 && Users.Count == 0 && Authors.Count == 0
        && Embeds.Count == 0;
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

/// <summary>
/// What other modules add to a post's page, set up just before each render (working copies and published pages alike):
/// Module.Seo's keyword links and related posts (<c>Seo.Linking.Rendering</c>, wired in the Web project when its package
/// is referenced). None registered: the page renders without them. It never fails a render.
/// </summary>
public interface IPostRenderExtras
{
    /// <param name="content">
    /// The tree about to be rendered, in <paramref name="culture"/>: its translation and its fields' value rules applied, so
    /// a value the page hides is not here.
    /// </param>
    Task BeforeRenderAsync(soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Post post, soft.square.net.DynamicFields.Rendering.Model.RenderContent content,
        string culture, CancellationToken ct);
}
