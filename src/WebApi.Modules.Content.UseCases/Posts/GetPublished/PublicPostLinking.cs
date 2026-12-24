using System.Text.Json;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Catalog;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>
/// A Keywords concept the post names, with what a renderer needs to link it in the body (Module.Seo's <c>Seo.Linking</c>):
/// its id as the post's values hold it, its slug (for the tag page), its names per language and its <c>sameAs</c> links.
/// <see cref="From"/>: where the post names it, by the values' schema.org property (<c>keywords</c>, <c>about</c>,
/// <c>mentions</c>; a value without one by its key), so a renderer can link only the kinds the policy names.
/// </summary>
public sealed record PostConcept(string Id, string Slug, IReadOnlyList<ConceptNames> Labels, IReadOnlyList<string> SameAs)
{
    public IReadOnlyList<string> From { get; init; } = [];
}

/// <summary>A concept's names in one language: the one shown (<see cref="Name"/>) and its alternative names (synonyms, abbreviations, transliterations).</summary>
public sealed record ConceptNames(string Language, string Name, IReadOnlyList<string> Alternates);

/// <summary>
/// The tenant's keyword-link settings, from Module.Seo's policy (its <c>linking</c> section, the names Module.Seo uses):
/// whether keyword links are on, the most links per post (<see cref="MaxLinks"/>; 0: none), the <c>rel</c> of links that
/// leave the site, the tag pages' path prefix (none: link the concept's first <c>sameAs</c>), the kinds of concepts linked
/// (<c>keywords</c>, <c>about</c>, <c>mentions</c>; empty: all) and the policy version they come from.
/// </summary>
public sealed record KeywordLinking(bool Enabled, int MaxLinks, string? Rel, string? TagPrefix, IReadOnlyList<string> Concepts, int? PolicyVersion);

/// <summary>
/// The concepts with these ids (Keywords), as <see cref="PostConcept"/>s without <see cref="PostConcept.From"/>; retired
/// and unknown ones left out. Null when Keywords cannot be asked (not installed, refused, down).
/// </summary>
public interface IPostConceptSource
{
    Task<IReadOnlyList<PostConcept>?> ConceptsAsync(IReadOnlyCollection<string> ids, CancellationToken ct);
}

/// <summary>The tenant's keyword-link settings; null when Module.Seo is not installed, has none, or cannot be asked.</summary>
public interface IKeywordLinkingSource
{
    Task<KeywordLinking?> LinkingAsync(CancellationToken ct);
}

/// <summary>
/// What the public post carries for keyword links, so a renderer links concepts without a second call: the post's concepts
/// (every Keyword value of its live document, root and children) and the policy's linking settings. Each part is left out
/// (null) when it cannot be read; the post is served either way.
/// </summary>
public sealed class PublicPostLinking(IRenderCatalogSource catalogs, IPostConceptSource concepts, IKeywordLinkingSource policy,
    ILogger<PublicPostLinking> log)
{
    /// <summary>The most concepts a post carries (the first ones its values name).</summary>
    public const int MaxConcepts = 50;

    public async Task<PublishedPost> AddAsync(PublishedPost post, CancellationToken ct)
    {
        var linking = policy.LinkingAsync(ct);
        var found = await ConceptsAsync(post.Document, ct);
        return post with { Concepts = found, Linking = await linking };
    }

    private async Task<IReadOnlyList<PostConcept>?> ConceptsAsync(PostDocument document, CancellationToken ct)
    {
        if (document.SchemaId == PostDocument.LegacySchemaId) return [];
        Dictionary<string, List<string>> named;
        try { named = await NamedAsync(PostRendering.Tree(document), ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogDebug(e, "DynamicFields did not answer: the public post carries no concepts");
            return null;
        }
        if (named.Count == 0) return [];
        if (await concepts.ConceptsAsync([.. named.Keys], ct) is not { } found) return null;
        return [.. named.Keys.Select(id => found.FirstOrDefault(c => c.Id == id)).OfType<PostConcept>()
            .Select(c => c with { From = named[c.Id] })];
    }

    /// <summary>
    /// The ids of the concepts the tree's texts link to with the editor's keyword link button (<see cref="RichTextHtml.KeywordIds"/>),
    /// in order, at most <see cref="MaxConcepts"/>. With <paramref name="translations"/>, also those in the translations of the
    /// tree's values (a translation of a value the tree does not hold is not shown).
    /// </summary>
    public static IReadOnlyList<string> LinkedIn(RenderContent root, IReadOnlyList<PostTranslation>? translations = null)
    {
        var ids = new List<string>();
        void Walk(RenderContent c, int depth)
        {
            if (depth > 12) return;
            if (c.Content.ValueKind == JsonValueKind.Object)
                foreach (var value in c.Content.EnumerateObject())
                {
                    ids.AddRange(LinkedIn(value.Value));
                    foreach (var translation in translations ?? [])
                        if (c.NodeId is { } node && translation.Nodes.TryGetValue(node, out var texts) && texts.TryGetValue(value.Name, out var text))
                            ids.AddRange(LinkedIn(text.Value));
                }
            foreach (var child in c.Children ?? []) Walk(child, depth + 1);
        }
        Walk(root, 1);
        return [.. ids.Distinct(StringComparer.Ordinal).Take(MaxConcepts)];
    }

    /// <summary>The concepts one value (a text, or a list of texts) links to.</summary>
    private static IEnumerable<string> LinkedIn(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => RichTextHtml.KeywordIds(value.GetString()),
        JsonValueKind.Array => value.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).SelectMany(i => RichTextHtml.KeywordIds(i.GetString())),
        _ => []
    };

    /// <summary>The ids of the concepts the tree's Keyword values name, in order, each with where it is named.</summary>
    public async Task<Dictionary<string, List<string>>> NamedAsync(RenderContent root, CancellationToken ct)
    {
        var named = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var fields = new Dictionary<(string, int), RenderField?>();
        async Task WalkAsync(RenderContent c, int depth)
        {
            if (depth > 12) return;
            if (!fields.TryGetValue((c.Field, c.FieldVersion), out var field))
                fields[(c.Field, c.FieldVersion)] = field = await catalogs.FieldAsync(c.Field, c.FieldVersion, ct);
            if (field is not null && c.Content.ValueKind == JsonValueKind.Object)
                foreach (var p in field.Properties.Where(p => p.Kind == PropertyKind.Keyword))
                {
                    if (!c.Content.TryGetProperty(p.Key, out var value)) continue;
                    var role = string.IsNullOrWhiteSpace(p.SchemaProperty) ? p.Key : p.SchemaProperty;
                    foreach (var item in value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Repeat(value, 1))
                    {
                        if (item.ValueKind != JsonValueKind.String || item.GetString()?.Trim() is not { Length: > 0 } id) continue;
                        if (!named.TryGetValue(id, out var from))
                        {
                            if (named.Count >= MaxConcepts) continue;
                            named[id] = from = [];
                        }
                        if (!from.Contains(role)) from.Add(role);
                    }
                }
            foreach (var child in c.Children ?? []) await WalkAsync(child, depth + 1);
        }
        await WalkAsync(root, 1);
        return named;
    }
}
