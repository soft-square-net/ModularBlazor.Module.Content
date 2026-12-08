using System.Text.Json;
using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.UseCases.RichText;

/// <summary>
/// Checks and cleans the rich text values a save changes (every path that writes values goes through here). A value is rich
/// text when its DynamicFields version says so (<see cref="IPostKindCatalog.RichTextKeysAsync"/>); for a schema
/// DynamicFields does not know, when it holds markup. A value that is not changed is neither checked nor touched.
/// <list type="bullet">
/// <item>no right (<see cref="RichTextLevel.None"/>): a changed rich text value is refused (403);</item>
/// <item>basic: its links, headings, lists, quotes and other formatting above the basic marks must stay exactly as they
/// were (403 otherwise; nothing is stripped);</item>
/// <item>both, and full: the value is cleaned (<see cref="RichTextHtml.Clean"/>) before it is saved.</item>
/// </list>
/// DynamicFields is only asked when the answer matters, and a save fails with 503 while it cannot answer.
/// </summary>
public sealed class RichTextGuard(IPostKindCatalog catalog)
{
    /// <summary>
    /// The values of one node as they are saved. <paramref name="before"/> is what the node holds now (undefined for a new
    /// one); <paramref name="alsoKept"/> are tags of another accepted source (a restored revision, a translation's source).
    /// </summary>
    public async Task<Result<JsonElement>> ValuesAsync(string schemaId, int schemaVersion, JsonElement before, JsonElement after,
        RichTextLevel level, CancellationToken ct, IReadOnlyCollection<string?>? alsoKept = null)
    {
        if (after.ValueKind != JsonValueKind.Object && before.ValueKind != JsonValueKind.Object) return Result.Success(after);
        var keys = Keys(before).Union(Keys(after), StringComparer.Ordinal)
            .Where(key => !Same(Value(before, key), Value(after, key)) && Matters(Value(before, key), Value(after, key), level))
            .ToList();
        if (keys.Count == 0) return Result.Success(after);

        IReadOnlySet<string>? rich;
        try
        {
            rich = await catalog.RichTextKeysAsync(schemaId, schemaVersion, ct);
        }
        catch (PostKindCatalogUnavailableException e)
        {
            return Result<JsonElement>.Unavailable(Core.Texts.T("The rich text values of {0} could not be read from DynamicFields: {1}", schemaId, e.Message));
        }

        JsonObject? cleaned = null;
        foreach (var key in keys)
        {
            var now = Value(before, key);
            var next = Value(after, key);
            var isRich = rich?.Contains(key) ?? (Texts(now).Concat(Texts(next)).Any(RichTextHtml.HasMarkup));
            if (!isRich) continue;
            var checkedValue = Check(key, now, next, level, alsoKept);
            if (!checkedValue.IsSuccess) return checkedValue.As<JsonElement>();
            if (next.ValueKind != JsonValueKind.Undefined && !Same(next, checkedValue.Value))
            {
                cleaned ??= JsonNode.Parse(after.GetRawText())!.AsObject();
                cleaned[key] = JsonNode.Parse(checkedValue.Value.GetRawText());
            }
        }
        return Result.Success(cleaned is null ? after : JsonSerializer.SerializeToElement(cleaned));
    }

    /// <summary>
    /// A node and everything below it as they are saved. <paramref name="before"/> holds the nodes that exist now by id (a
    /// node not in it is new); <paramref name="levelOf"/> says what the caller may do in each node.
    /// </summary>
    public async Task<Result<PostNode>> NodeAsync(PostNode after, IReadOnlyDictionary<string, PostNode> before,
        Func<PostNode, Task<RichTextLevel>> levelOf, CancellationToken ct, IReadOnlyDictionary<string, PostNode>? alsoKept = null)
    {
        var level = await levelOf(after);
        var current = before.GetValueOrDefault(after.NodeId ?? "");
        var kept = alsoKept?.GetValueOrDefault(after.NodeId ?? "") is { } other ? Strings(other.Content) : null;
        var values = await ValuesAsync(after.SchemaId, after.SchemaVersion, current?.Content ?? default, after.Content, level, ct, kept);
        if (!values.IsSuccess) return values.As<PostNode>();

        List<PostNode>? children = null;
        for (var i = 0; i < (after.Children?.Count ?? 0); i++)
        {
            var child = await NodeAsync(after.Children![i], before, levelOf, ct, alsoKept);
            if (!child.IsSuccess) return child;
            if (ReferenceEquals(child.Value, after.Children[i])) continue;
            children ??= [.. after.Children];
            children[i] = child.Value;
        }
        var unchanged = Same(values.Value, after.Content) && children is null;
        return Result.Success(unchanged ? after : after with { Content = values.Value, Children = children ?? after.Children! });
    }

    /// <summary>
    /// A post's document as it is saved: the root by <paramref name="rootLevel"/>, each node by <paramref name="levelOf"/>.
    /// <paramref name="current"/> is the working document (null for a new post), <paramref name="others"/> further nodes that
    /// exist now (the contents' own trees, the tray's included).
    /// </summary>
    public async Task<Result<PostDocument>> DocumentAsync(PostDocument after, PostDocument? current, IEnumerable<PostNode> others,
        Func<PostNode, Task<RichTextLevel>> levelOf, RichTextLevel rootLevel, CancellationToken ct)
    {
        var before = RichTextNodes.ById([.. others, .. current?.Children ?? []]);
        var root = await ValuesAsync(after.SchemaId, after.SchemaVersion, current?.Content ?? default, after.Content, rootLevel, ct);
        if (!root.IsSuccess) return root.As<PostDocument>();
        List<PostNode> children = [];
        foreach (var child in after.Children ?? [])
        {
            var node = await NodeAsync(child, before, levelOf, ct);
            if (!node.IsSuccess) return node.As<PostDocument>();
            children.Add(node.Value);
        }
        return Result.Success(after with { Content = root.Value, Children = after.Children is null ? null! : children });
    }

    /// <summary>
    /// A translation's rich text values as they are saved. What a value must keep (for basic) is what the language's
    /// translation holds now, or, for a new one, what the source value holds. Values the document does not have are left
    /// for the post's own checks.
    /// </summary>
    public async Task<Result<IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>>>> TranslationAsync(Post post,
        string language, IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>> nodes, RichTextLevel level,
        CancellationToken ct)
    {
        if (nodes is null) return Result.Success(nodes!);
        var document = post.Working;
        var byId = RichTextNodes.ById(document.Children ?? []);
        var current = post.Translations.FirstOrDefault(t => string.Equals(t.Language, language.Trim(), StringComparison.OrdinalIgnoreCase));
        Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>? changed = null;
        foreach (var (id, values) in nodes)
        {
            var isRoot = id == PostTranslationRules.RootId;
            if (values is null || (!isRoot && !byId.ContainsKey(id))) continue;
            var (schema, version, content) = isRoot
                ? (document.SchemaId, document.SchemaVersion, document.Content)
                : (byId[id].SchemaId, byId[id].SchemaVersion, byId[id].Content);
            Dictionary<string, TranslatedText>? cleaned = null;
            foreach (var (key, text) in values)
            {
                if (text is null) continue;
                var source = Value(content, key);
                if (source.ValueKind == JsonValueKind.Undefined) continue;
                var before = current?.Nodes.GetValueOrDefault(id)?.GetValueOrDefault(key)?.Value ?? source;
                if (Same(before, text.Value) || !Matters(before, text.Value, level)) continue;

                IReadOnlySet<string>? rich;
                try
                {
                    rich = await catalog.RichTextKeysAsync(schema, version, ct);
                }
                catch (PostKindCatalogUnavailableException e)
                {
                    return Result<IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>>>.Unavailable(
                        Core.Texts.T("The rich text values of {0} could not be read from DynamicFields: {1}", schema, e.Message));
                }
                if (!(rich?.Contains(key) ?? Texts(source).Concat(Texts(text.Value)).Any(RichTextHtml.HasMarkup))) continue;
                var result = Check(key, before, text.Value, level, [.. Texts(source)]);
                if (!result.IsSuccess) return result.As<IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>>>();
                if (!Same(result.Value, text.Value))
                {
                    cleaned ??= values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
                    cleaned[key] = text with { Value = result.Value };
                }
            }
            if (cleaned is not null)
            {
                changed ??= nodes.ToDictionary(n => n.Key, n => n.Value, StringComparer.Ordinal);
                changed[id] = cleaned;
            }
        }
        return Result.Success<IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>>>(changed ?? nodes);
    }

    /// <summary>
    /// One rich text value (a string, or a list of strings): refused, or the value to save. Public for translations, whose
    /// values stand alone.
    /// </summary>
    public static Result<JsonElement> Check(string key, JsonElement before, JsonElement after, RichTextLevel level,
        IReadOnlyCollection<string?>? alsoKept = null)
    {
        if (level == RichTextLevel.None)
            return Result<JsonElement>.Forbidden(Core.Texts.T("You may not change the rich text '{0}' ({1}).", key, ContentPermissions.RichTextBasic));

        var kept = RichTextHtml.Tags(Texts(before).Concat(alsoKept ?? []));
        var cleaned = after.ValueKind switch
        {
            JsonValueKind.String => JsonSerializer.SerializeToElement(RichTextHtml.Clean(after.GetString()!, kept)),
            JsonValueKind.Array => JsonSerializer.SerializeToElement(after.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.String
                    ? (JsonNode?)JsonValue.Create(RichTextHtml.Clean(item.GetString()!, kept))
                    : JsonNode.Parse(item.GetRawText()))
                .ToList()),
            _ => after
        };

        if (level == RichTextLevel.Basic)
        {
            var was = Texts(before).SelectMany(t => RichTextHtml.Formatting(RichTextHtml.Clean(t, kept)));
            var now = Texts(cleaned).SelectMany(RichTextHtml.Formatting);
            if (!was.SequenceEqual(now, StringComparer.Ordinal))
                return Result<JsonElement>.Forbidden(
                    Core.Texts.T("You may not add, change or remove links, headings, lists or quotes in '{0}' ({1}).", key, ContentPermissions.RichTextFull));
        }
        return Result.Success(cleaned);
    }

    /// <summary>
    /// Whether a changed value needs the field's answer: without any right every changed text does; basic only where there
    /// is markup; full only where there is markup to clean.
    /// </summary>
    private static bool Matters(JsonElement before, JsonElement after, RichTextLevel level) => level switch
    {
        RichTextLevel.None => Texts(before).Concat(Texts(after)).Any(),
        RichTextLevel.Basic => Texts(before).Concat(Texts(after)).Any(t => t.Contains('<')),
        _ => Texts(after).Any(t => t.Contains('<'))
    };

    private static IEnumerable<string> Keys(JsonElement values) =>
        values.ValueKind == JsonValueKind.Object ? values.EnumerateObject().Select(p => p.Name) : [];

    private static JsonElement Value(JsonElement values, string key) =>
        values.ValueKind == JsonValueKind.Object && values.TryGetProperty(key, out var v) ? v : default;

    /// <summary>The texts of a value: itself, or the strings of a list.</summary>
    private static IEnumerable<string> Texts(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Array => value.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!),
        _ => []
    };

    private static IReadOnlyCollection<string?> Strings(JsonElement values) =>
        values.ValueKind == JsonValueKind.Object ? [.. values.EnumerateObject().SelectMany(p => Texts(p.Value))] : [];

    private static bool Same(JsonElement a, JsonElement b)
    {
        if (a.ValueKind == JsonValueKind.Undefined || b.ValueKind == JsonValueKind.Undefined) return a.ValueKind == b.ValueKind;
        return JsonElement.DeepEquals(a, b);
    }
}
