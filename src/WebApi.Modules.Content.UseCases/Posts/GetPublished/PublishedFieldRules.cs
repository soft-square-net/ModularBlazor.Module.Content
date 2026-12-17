using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.DynamicFields.Rendering.Model;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished;

/// <summary>
/// DynamicFields' published field versions, for the value rules of what readers get (<see cref="PublishedFieldRules"/>):
/// asked as Content itself, whoever is reading the post. Null when DynamicFields has no such field version; throws when
/// it does not answer.
/// </summary>
public interface IPublishedFields
{
    Task<RenderField?> FieldAsync(string key, int version, CancellationToken ct);
}

/// <summary>A published document as its fields' value rules leave it, and whether DynamicFields had the root's field.</summary>
public sealed record RuledDocument(PostDocument Document, string Body, bool RootFound);

/// <summary>
/// DynamicFields' value rules (its <c>docs/field-rules.md</c>) on what readers get of a published post. The stored
/// snapshot holds every value as written, so it is not served as it is: a value its show-when rule hides is not there,
/// and a calculated value is the computed one, as on the post's page. Each content by its own field, after the
/// translations, with an empty caption, alt or credit read as its pinned text (MD2), as the page reads them.
/// <list type="bullet">
/// <item>The plain body is the root's <c>body</c> when the kind has one and the root holds none: hidden, it is empty;
/// calculated, it is the computed text.</item>
/// <item>A hidden file's pin (<see cref="PostAssetPins"/>) goes with it, unless a value that stays names the same file.</item>
/// <item>A content whose field version DynamicFields does not have is not on the page and its rules cannot be read: its
/// values and the contents in it are left out.</item>
/// </list>
/// </summary>
public sealed class PublishedFieldRules(IPublishedFields fields, ILogger<PublishedFieldRules> log)
{
    /// <summary>Contents nested deeper are left out. A document this deep is refused long before, when it is saved.</summary>
    private const int MaxDepth = 32;

    private const string BodyKey = PostTranslationRules.BodyKey;

    /// <summary>
    /// The post as readers get it. Unavailable (503) when DynamicFields does not answer for one of its fields or has none
    /// for its root: without the rules nobody knows which of the stored values are hidden, so none is served.
    /// </summary>
    public async Task<Result<PublishedPost>> ReadAsync(PublishedPost post, CancellationToken ct)
    {
        RuledDocument read;
        try { read = await ApplyAsync(post.Document, post.Body, post.Language, ct); }
        catch (Exception e) when (Unanswered(e, ct))
        {
            log.LogWarning(e, "DynamicFields did not answer for the value rules of post {Post}; the post is not served", post.Id);
            return Result<PublishedPost>.Unavailable(Texts.T("DynamicFields could not be reached to read the post."));
        }
        if (read.RootFound) return post with { Document = read.Document, Body = read.Body };
        log.LogWarning("DynamicFields has no field {Field} version {Version} for the value rules of post {Post}; the post is not served",
            post.Document.SchemaId, post.Document.SchemaVersion, post.Id);
        return Result<PublishedPost>.Unavailable(Texts.T("DynamicFields gave no field {0} version {1} to read the post with.",
            post.Document.SchemaId, post.Document.SchemaVersion));
    }

    /// <summary>
    /// <paramref name="document"/> (its translations applied) and its <paramref name="plainBody"/> as the rules leave them,
    /// in <paramref name="culture"/>. Throws when DynamicFields does not answer (<see cref="Unanswered"/>).
    /// </summary>
    public async Task<RuledDocument> ApplyAsync(PostDocument document, string plainBody, string culture, CancellationToken ct)
    {
        var known = new Dictionary<(string, int), RenderField?>();
        async Task<RenderField?> FieldAsync(string key, int version)
        {
            if (!known.TryGetValue((key, version), out var field)) known[(key, version)] = field = await fields.FieldAsync(key, version, ct);
            return field;
        }

        async Task<IReadOnlyList<PostNode>> NodesAsync(IReadOnlyList<PostNode>? nodes, int depth)
        {
            var read = new List<PostNode>();
            foreach (var node in nodes ?? [])
                read.Add(depth <= MaxDepth && await FieldAsync(node.SchemaId, node.SchemaVersion) is { } field
                    ? node with { Content = Apply(node.Content, Evaluate(field, node.Content, culture)), Children = await NodesAsync(node.Children, depth + 1) }
                    : node with { Content = Nothing(), Children = [] });
            return read;
        }

        // A root made from a title and a body only is no field of DynamicFields: it has no rules.
        if (document.SchemaId == PostDocument.LegacySchemaId)
            return new(document with { Children = await NodesAsync(document.Children, 1) }, plainBody, RootFound: true);
        if (await FieldAsync(document.SchemaId, document.SchemaVersion) is not { } root)
            return new(document with { Content = Nothing(), Children = await NodesAsync(document.Children, 1) }, "", RootFound: false);

        var stored = document.Content;
        // As the page reads it (PostRendering): the plain body is the root's body value when the root holds none.
        var beside = !string.IsNullOrWhiteSpace(plainBody) && root.Property(BodyKey) is not null
                     && stored.ValueKind == JsonValueKind.Object && !stored.TryGetProperty(BodyKey, out _);
        var state = Evaluate(root, beside ? WithBody(stored, plainBody) : stored, culture);
        var body = state is null ? plainBody
            : !state.IsVisible(BodyKey) ? ""
            : state.IsCalculated(BodyKey) ? Text(state.Get(BodyKey))
            : plainBody;
        return new(document with { Content = Apply(stored, state), Children = await NodesAsync(document.Children, 1) }, body, RootFound: true);
    }

    /// <summary>Whether <paramref name="e"/> is DynamicFields not answering (down, refused, too slow, not readable).</summary>
    public static bool Unanswered(Exception e, CancellationToken ct) =>
        e is HttpRequestException or JsonException or InvalidOperationException || (e is TaskCanceledException && !ct.IsCancellationRequested);

    /// <summary>What the field's rules make of one content; null when the field has none.</summary>
    private static LogicState? Evaluate(RenderField field, JsonElement content, string culture)
    {
        if (!field.Properties.Any(p => p.Rules is not null)) return null;
        var values = RenderLogic.ValuesOf(field);
        return ValueLogic.HasRules(values) ? ValueLogic.Evaluate(values, PublishedAssetTexts.Fill(content, field, culture) ?? content) : null;
    }

    /// <summary>
    /// The stored content as the rules leave it: hidden values out, calculated ones computed, without the pins of files
    /// only a hidden value names. The pinned texts read for the conditions are not written into it.
    /// </summary>
    private static JsonElement Apply(JsonElement stored, LogicState? state)
    {
        if (state is null) return stored;
        var applied = state.Apply(stored);
        if (applied.ValueKind != JsonValueKind.Object || !applied.TryGetProperty(PostAssetPins.Key, out var pins) || pins.ValueKind != JsonValueKind.Object)
            return applied;

        var removed = Values(stored).Where(p => !applied.TryGetProperty(p.Name, out _)).Select(p => p.Value.GetRawText()).ToList();
        if (removed.Count == 0) return applied;
        var stay = Values(applied).Select(p => p.Value.GetRawText()).ToList();
        var gone = pins.EnumerateObject().Select(p => p.Name)
            .Where(file => Names(removed, file) && !Names(stay, file)).ToList();
        if (gone.Count == 0) return applied;

        var copy = JsonNode.Parse(applied.GetRawText())!.AsObject();
        var left = copy[PostAssetPins.Key]!.AsObject();
        foreach (var file in gone) left.Remove(file);
        if (left.Count == 0) copy.Remove(PostAssetPins.Key);
        return JsonSerializer.SerializeToElement(copy);
    }

    private static IEnumerable<JsonProperty> Values(JsonElement content) =>
        content.ValueKind == JsonValueKind.Object ? content.EnumerateObject().Where(p => p.Name != PostAssetPins.Key) : [];

    private static bool Names(List<string> values, string file) => values.Any(v => v.Contains(file, StringComparison.OrdinalIgnoreCase));

    private static JsonElement WithBody(JsonElement content, string body)
    {
        var values = JsonNode.Parse(content.GetRawText())!.AsObject();
        values[BodyKey] = body;
        return JsonSerializer.SerializeToElement(values);
    }

    private static string Text(JsonElement? value) => value switch
    {
        null => "",
        { ValueKind: JsonValueKind.String } text => text.GetString() ?? "",
        { } other => other.GetRawText()
    };

    private static JsonElement Nothing() => JsonSerializer.SerializeToElement(new { });
}
