using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.Seo.Linking.Rendering;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;
using SeoConcept = soft.square.net.Seo.Linking.Rendering.PostConcept;

namespace soft.square.net.WebApi.Modules.Content.Web.Configurations;

/// <summary>
/// Module.Seo's parts of Content's rendered pages (Seo PR #10's follow-ups for Content), compiled only when the
/// <c>soft.square.net.Seo.Linking.Rendering</c> package is referenced (<c>SeoLinkingRenderingVersion</c> in
/// Directory.Build.props): the keyword-link hook and the scoped <see cref="SeoRenderScope"/>
/// (<see cref="SeoRenderingServices.AddSeoRendering"/>), <c>seo.related</c>'s posts from Module.Seo through Content's
/// gateway, and <see cref="SeoPostRenderExtras"/>, which fills the scope before every render.
/// </summary>
public static partial class ServiceConfigs
{
    static partial void AddSeoLinking(IServiceCollection services)
    {
        services.AddSeoRendering();
        services.AddScoped<IRelatedPostSource, GatewayRelatedPosts>();
        services.AddScoped<IPostRenderExtras, SeoPostRenderExtras>();
    }
}

/// <summary>
/// Fills <see cref="SeoRenderScope"/> for one render: the post (its id, public id, section and concepts) and the keyword
/// links of the page's language, built as <see cref="KeywordLinkRequests.For"/> builds them from the public post: the
/// concepts its Keyword values name (Keywords' names), the policy's linking settings and the post's own
/// <c>keywordLinks</c> / <c>keywordLinkExceptions</c>. Without settings (Module.Seo not installed or not answering) there
/// are no keyword links.
/// </summary>
public sealed class SeoPostRenderExtras(SeoRenderScope scope, PublicPostLinking linking, IPostConceptSource concepts,
    IKeywordLinkingSource policy, ILogger<SeoPostRenderExtras> log) : IPostRenderExtras
{
    public async Task BeforeRenderAsync(Post post, RenderContent content, string culture, CancellationToken ct)
    {
        scope.PostId = post.Id.ToString(CultureInfo.InvariantCulture);
        scope.PublicId = post.StablePublicId;
        scope.Section = string.IsNullOrWhiteSpace(post.PrimaryCategoryId) ? null : post.PrimaryCategoryId;
        scope.KeywordLinks = null;
        scope.Related = null;

        var settings = policy.LinkingAsync(ct);
        var named = await linking.NamedAsync(content, ct);
        scope.Concepts = [.. named.Keys];
        if (await settings is not { } linkingSettings)
        {
            log.LogDebug("No keyword-link settings for post {Post}: rendered without keyword links", post.Id);
            return;
        }
        var found = named.Count == 0 ? [] : await concepts.ConceptsAsync([.. named.Keys], ct) ?? [];
        // A concept an editor linked in the text already has its link on the page.
        var byHand = PublicPostLinking.LinkedIn(content).ToHashSet(StringComparer.Ordinal);
        var picked = named.Keys.Where(id => !byHand.Contains(id)).Select(id => found.FirstOrDefault(c => c.Id == id)).OfType<UseCases.Posts.GetPublished.PostConcept>()
            .Select(c => new SeoConcept(c.Id, c.Slug, [.. c.Labels.Select(l => new PostConceptNames(l.Language, l.Name, l.Alternates))], c.SameAs,
                named[c.Id]))
            .ToList();
        scope.KeywordLinks = KeywordLinkRequests.For(culture, picked,
            new PostLinking(linkingSettings.Enabled, linkingSettings.MaxLinks, linkingSettings.Rel, linkingSettings.TagPrefix,
                linkingSettings.Concepts, linkingSettings.PolicyVersion),
            content.Content);
    }
}

/// <summary>
/// <c>seo.related</c>'s posts from Module.Seo (<c>GET /api/seo/related</c>, anonymous) through Content's gateway, with the
/// request's tenant. Empty when Module.Seo is not installed or does not answer: a page never fails for it.
/// </summary>
public sealed class GatewayRelatedPosts(RenderGateway gateway, ILogger<GatewayRelatedPosts> log) : IRelatedPostSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<RelatedPost>> RelatedAsync(RelatedPostsQuery query, CancellationToken ct)
    {
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync("api/seo/related?" + query.ToQueryString(), ct);
            if (!response.IsSuccessStatusCode) return [];
            return await response.Content.ReadFromJsonAsync<List<RelatedPost>>(Json, ct) ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "Module.Seo did not answer for the related posts");
            return [];
        }
    }
}
