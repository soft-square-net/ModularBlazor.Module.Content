using soft.square.net.DynamicFields.Rendering.Logic;
using soft.square.net.WebApi.Modules.Content.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Contents;

/// <summary>A field's values as pinning sees them: its schema.org type and, per value, what the slot rule needs.</summary>
public sealed record AssetField(string SchemaType, IReadOnlyList<AssetFieldValue> Values)
{
    /// <summary>The field's values as its value rules read them; null when it has none.</summary>
    public IReadOnlyList<LogicValue>? Rules { get; init; }
}

/// <summary>One value of a field: its key, whether it is a file (Asset) or a text, a list, always required, and its schema.org property.</summary>
public sealed record AssetFieldValue(string Key, bool IsAsset, bool IsText, bool Multiple, bool Required, string? SchemaProperty, string? Label = null)
{
    /// <summary>Whether DynamicFields' rules ask something of the file itself (its extension, size or pixels).</summary>
    public bool HasFileRules { get; init; }
}

/// <summary>A file at publish: its current version in Storage (null: unknown) and Media's texts by language → name (null: Media did not answer for it).</summary>
public sealed record AssetFile(int? Version, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Texts)
{
    /// <summary>An image's size at publish, kept in the pin so that a withdrawal's placeholder keeps the layout (MD3).</summary>
    public int? Width { get; init; }
    public int? Height { get; init; }
}

/// <summary>
/// What pinning asks other modules (Infrastructure, over the gateway with Content's service client): DynamicFields'
/// published field versions, Storage's current file versions and Media's texts, and Storage's holds.
/// </summary>
public interface IAssetPinningPorts
{
    /// <summary>A published field version; null when DynamicFields does not know it or cannot be reached.</summary>
    Task<AssetField?> FieldAsync(string key, int version, CancellationToken ct);

    /// <summary>The files by id (ids Storage or Media do not know are left out).</summary>
    Task<IReadOnlyDictionary<string, AssetFile>> FilesAsync(IReadOnlyCollection<string> fileIds, CancellationToken ct);

    /// <summary>
    /// Makes Storage's holds of <c>owner=content, reference=post:{postId}</c> exactly these file versions (none: releases
    /// them all). False when Storage could not be asked (not configured, refused, unreachable): logged, never thrown.
    /// </summary>
    Task<bool> SyncHoldsAsync(int postId, IReadOnlyList<(Guid FileId, int Version)> holds, CancellationToken ct);
}

/// <summary>
/// MD2 at publish: pins, in the document a post goes live with, every file it shows to the file's current version, with
/// Media's caption, alt and credit then (<see cref="PostAssetPins"/>), so the live post keeps them until it is republished
/// or taken down; then holds those versions in Storage so their version-addressed URLs keep serving. A content's own
/// caption, alt or credit (any filled one) overrides Media's; an empty one shows Media's. A required alt left empty needs
/// Media's text in the post's language: without it the publication is refused.
/// <para>Best effort where other modules fail: a file Storage does not answer for goes live unpinned (its URLs follow
/// the current version), and a failed hold sync is logged. Nothing here changes the working document.</para>
/// </summary>
public sealed class AssetPinning(IAssetPinningPorts ports, ILogger<AssetPinning> log)
{
    /// <summary>The most files one publication pins (the rest go live unpinned).</summary>
    public const int MaxFiles = 200;

    /// <summary>The document with each node's pins written (replacing any it had); the same document when there is nothing to pin.</summary>
    /// <param name="language">The language the post is written in: a required alt left empty needs Media's text in it.</param>
    /// <param name="requireAlts">False to pin without that check (the clock: it was made when the post was scheduled).</param>
    /// <exception cref="DomainException">A required alt is empty and Media has none for the file in <paramref name="language"/>.</exception>
    public async Task<PostDocument> PinAsync(PostDocument document, string? language, bool requireAlts, CancellationToken ct)
    {
        var fields = new Dictionary<(string, int), AssetField?>();
        async Task<AssetField?> FieldOf(string key, int version)
        {
            if (!fields.TryGetValue((key, version), out var field))
                fields[(key, version)] = field = await ports.FieldAsync(key, version, ct);
            return field;
        }

        // Every node with the ids of its file values.
        var nodes = new List<(JsonElement Content, AssetField Field, List<string> Ids)>();
        async Task Visit(string schemaId, int version, JsonElement content)
        {
            if (await FieldOf(schemaId, version) is not { } field) return;
            var ids = FileIds(field, content);
            if (ids.Count > 0) nodes.Add((content, field, ids));
        }
        await Visit(document.SchemaId, document.SchemaVersion, document.Content);
        foreach (var node in Walk(document.Children)) await Visit(node.SchemaId, node.SchemaVersion, node.Content);

        var wanted = nodes.SelectMany(n => n.Ids).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxFiles).ToList();
        if (wanted.Count == 0) return PostAssetPins.Strip(document);
        var files = await ports.FilesAsync(wanted, ct);
        if (files.Count < wanted.Count)
            log.LogWarning("{Missing} of {Count} files of a publication were not found in Storage; they go live unpinned", wanted.Count - files.Count, wanted.Count);

        if (requireAlts) RequireAlts(nodes, files, language);
        return Rewrite(document, field => fields.GetValueOrDefault(field), files);
    }

    /// <summary>Holds what the live document pins (none: releases the post's holds). Best effort.</summary>
    public Task<bool> HoldAsync(int postId, PostDocument? live, CancellationToken ct) =>
        ports.SyncHoldsAsync(postId, live is null ? [] : PostAssetPins.Versions(live), ct);

    /// <summary>The ids of the field's file values in a content (single values and lists).</summary>
    public static List<string> FileIds(AssetField field, JsonElement content)
    {
        var ids = new List<string>();
        if (content.ValueKind != JsonValueKind.Object) return ids;
        foreach (var value in field.Values.Where(v => v.IsAsset))
        {
            if (!content.TryGetProperty(value.Key, out var v)) continue;
            if (v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } one) ids.Add(one);
            else if (v.ValueKind == JsonValueKind.Array)
                ids.AddRange(v.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!.Trim()).Where(i => i.Length > 0));
        }
        return ids;
    }

    /// <summary>
    /// The caption, alt and credit values ("slots") of each single file value: file key → (alt / caption / credit → value).
    /// The same rule as DynamicFields' <c>AssetTexts</c>: <c>{key}Alt</c>, <c>alt</c>, an ImageObject's <c>description</c>;
    /// <c>{key}Caption</c>, or with one file value <c>caption</c> / schema.org <c>caption</c>; <c>{key}Credit</c>, or
    /// <c>credit</c> / <c>creditText</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, AssetFieldValue>> Slots(AssetField field)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, AssetFieldValue>>(StringComparer.Ordinal);
        var files = field.Values.Where(v => v.IsAsset).ToList();
        foreach (var asset in files.Where(a => !a.Multiple))
        {
            AssetFieldValue? Text(string key) => field.Values.FirstOrDefault(v => v.Key == key && v.IsText && !v.Multiple && v.Key != asset.Key);
            AssetFieldValue? Schema(string name) => field.Values.FirstOrDefault(v => v.SchemaProperty == name && v.IsText && !v.Multiple && v.Key != asset.Key);
            var single = files.Count == 1;
            var alt = Text(asset.Key + "Alt") ?? Text("alt") ?? (field.SchemaType.EndsWith("ImageObject", StringComparison.Ordinal) ? Schema("description") : null);
            var caption = Text(asset.Key + "Caption") ?? (single ? Text("caption") ?? Schema("caption") : null);
            var credit = Text(asset.Key + "Credit") ?? (single ? Text("credit") ?? Schema("creditText") : null);
            var slots = new Dictionary<string, AssetFieldValue>(StringComparer.Ordinal);
            if (alt is not null) slots["alt"] = alt;
            if (caption is not null && caption.Key != alt?.Key) slots["caption"] = caption;
            if (credit is not null && credit.Key != alt?.Key && credit.Key != caption?.Key) slots["credit"] = credit;
            if (slots.Count > 0) result[asset.Key] = slots;
        }
        return result;
    }

    /// <summary>A text in a language (<c>ar-EG</c>), else its parent language (<c>ar</c>); never another language.</summary>
    public static string? TextIn(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? texts, string? language, string name)
    {
        if (texts is null || string.IsNullOrWhiteSpace(language)) return null;
        foreach (var tag in new[] { language, language.Split('-')[0] }.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var (lang, byName) in texts)
                if (string.Equals(lang, tag, StringComparison.OrdinalIgnoreCase) && byName.TryGetValue(name, out var text) && !string.IsNullOrWhiteSpace(text))
                    return text.Trim();
        return null;
    }

    private static void RequireAlts(List<(JsonElement Content, AssetField Field, List<string> Ids)> nodes, IReadOnlyDictionary<string, AssetFile> files,
        string? language)
    {
        foreach (var (content, field, _) in nodes)
        {
            // Required for this content: always, or while its rule holds (e.g. "alt text is required when the image is set").
            // DynamicFields leaves a set file's alt to this check, whichever of the two asks for it.
            var rules = field.Rules is { } values ? ValueLogic.Evaluate(values, content) : null;
            foreach (var (assetKey, slots) in Slots(field))
            {
                if (!slots.TryGetValue("alt", out var alt) || !(rules?.IsRequired(alt.Key) ?? alt.Required)) continue;
                if (Text(content, alt.Key) is not null) continue; // the content's own
                if (Text(content, assetKey) is not { } id || files.GetValueOrDefault(id) is not { Texts: { } texts }) continue; // unknown: not blocked
                if (TextIn(texts, language, "alt") is not null) continue;
                throw new DomainException(
                    Texts.T("{0} is required: write it, or describe file {1} in Media{2}.", alt.Label ?? alt.Key, id, (string.IsNullOrWhiteSpace(language) ? "" : $" in '{language}'")));
            }
        }
    }

    private static PostDocument Rewrite(PostDocument document, Func<(string, int), AssetField?> fields, IReadOnlyDictionary<string, AssetFile> files)
    {
        JsonElement Pin(string schemaId, int version, JsonElement content)
        {
            content = PostAssetPins.Strip(content);
            if (fields((schemaId, version)) is not { } field || content.ValueKind != JsonValueKind.Object) return content;
            var ids = FileIds(field, content).Distinct(StringComparer.OrdinalIgnoreCase).Where(files.ContainsKey).ToList();
            if (ids.Count == 0) return content;
            var pins = new JsonObject();
            foreach (var id in ids.OrderBy(i => i, StringComparer.Ordinal))
            {
                var file = files[id];
                var pin = new JsonObject();
                if (file.Version is { } v) pin["fileVersion"] = v;
                if (file.Width is > 0 && file.Height is > 0)
                {
                    pin["width"] = file.Width;
                    pin["height"] = file.Height;
                }
                var texts = new JsonObject();
                foreach (var (language, byName) in (file.Texts ?? new Dictionary<string, IReadOnlyDictionary<string, string>>()).OrderBy(t => t.Key, StringComparer.Ordinal))
                {
                    var one = new JsonObject();
                    foreach (var (name, text) in byName.Where(t => !string.IsNullOrWhiteSpace(t.Value)).OrderBy(t => t.Key, StringComparer.Ordinal))
                        one[name] = text.Trim();
                    if (one.Count > 0) texts[language] = one;
                }
                if (texts.Count > 0) pin["texts"] = texts;
                pins[id] = pin;
            }
            var copy = JsonNode.Parse(content.GetRawText())!.AsObject();
            copy[PostAssetPins.Key] = pins;
            return JsonSerializer.SerializeToElement(copy);
        }

        IReadOnlyList<PostNode> Nodes(IReadOnlyList<PostNode>? nodes, int depth) =>
            depth > 16 ? nodes ?? [] : [.. (nodes ?? []).Select(n => n with { Content = Pin(n.SchemaId, n.SchemaVersion, n.Content), Children = Nodes(n.Children, depth + 1) })];

        return document with { Content = Pin(document.SchemaId, document.SchemaVersion, document.Content), Children = Nodes(document.Children, 1) };
    }

    private static string? Text(JsonElement content, string key) =>
        content.ValueKind == JsonValueKind.Object && content.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString()!.Trim() is { Length: > 0 } t ? t : null;

    private static IEnumerable<PostNode> Walk(IReadOnlyList<PostNode>? nodes, int depth = 1) =>
        depth > 16 ? [] : (nodes ?? []).SelectMany(n => Walk(n.Children, depth + 1).Prepend(n));
}
