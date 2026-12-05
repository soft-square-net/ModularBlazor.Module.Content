using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.Core.Revisions;

/// <summary>
/// Computes a <see cref="RevisionDiff"/> between two node trees (a content's node, or a post's document as a root node),
/// matching nodes by their node id: changed, added, removed and moved nodes; per value, word-level text changes, asset
/// changes and the rest as before/after; style changes apart. Pure: the field titles, labels and kinds come from
/// <c>fields</c> (DynamicFields' published field versions, fetched by the caller); without them labels are the keys.
/// </summary>
public static class RevisionDiffer
{
    /// <summary>The value keys an asset's texts are read from, in the node that holds it (the first that has text wins).</summary>
    public static readonly string[] CaptionKeys = ["caption", "description"], AltKeys = ["alt", "altText"], CreditKeys = ["credit", "creditText"];

    /// <param name="contentNodes">In a post's diff: the node ids of the post's shared contents, by content id (restore goes there).</param>
    public static RevisionDiff Compare(string subject, string subjectId, RevisionSide fromSide, PostNode from, RevisionSide toSide, PostNode to,
        Func<string, int, DiffField?> fields, IReadOnlyDictionary<string, Guid>? contentNodes = null, bool fieldsKnown = true)
    {
        var before = Flatten(from, contentNodes);
        var after = Flatten(to, contentNodes);
        var beforeIds = before.ToDictionary(n => n.Node.NodeId, StringComparer.Ordinal);
        var afterIds = after.ToDictionary(n => n.Node.NodeId, StringComparer.Ordinal);
        var moved = MovedIds(before, after, beforeIds);

        // Removed nodes go right after the closest node before them (older side, reading order) that the newer side still has.
        var removedAfter = new Dictionary<string, List<Flat>>(StringComparer.Ordinal);
        var leading = new List<Flat>();
        string? anchor = null;
        foreach (var flat in before)
        {
            if (afterIds.ContainsKey(flat.Node.NodeId)) { anchor = flat.Node.NodeId; continue; }
            if (anchor is null) leading.Add(flat);
            else (removedAfter.TryGetValue(anchor, out var list) ? list : removedAfter[anchor] = []).Add(flat);
        }

        var nodes = new List<NodeDiff>();
        nodes.AddRange(leading.Select(r => Removed(r, fields)));
        foreach (var flat in after)
        {
            nodes.Add(beforeIds.TryGetValue(flat.Node.NodeId, out var old)
                ? Matched(old, flat, moved.Contains(flat.Node.NodeId), fields)
                : Added(flat, fields));
            if (removedAfter.TryGetValue(flat.Node.NodeId, out var gone)) nodes.AddRange(gone.Select(r => Removed(r, fields)));
        }

        var summary = new DiffSummary(
            nodes.Count(n => n.Change == DiffChange.Changed),
            nodes.Count(n => n.Change == DiffChange.Added),
            nodes.Count(n => n.Change == DiffChange.Removed),
            nodes.Count(n => n.Moved),
            nodes.Count(n => n.Change == DiffChange.Changed && n.Style.Count > 0));
        var identical = nodes.All(n => n.Change == DiffChange.Unchanged && !n.Moved);
        return new RevisionDiff(subject, subjectId, fromSide, toSide, identical, summary, nodes, fieldsKnown);
    }

    /// <summary>The post's document as one root node (<see cref="PostTranslationRules.RootId"/>), the way the differ walks it.</summary>
    public static PostNode RootOf(PostDocument document, string postKind) =>
        new(PostTranslationRules.RootId, postKind, document.SchemaId, document.SchemaVersion, document.Content, document.Style, document.Children ?? []);

    /// <summary>Every node of a tree with what the differ needs of it, in reading order (a parent before what it holds).</summary>
    private static List<Flat> Flatten(PostNode root, IReadOnlyDictionary<string, Guid>? contentNodes)
    {
        var byNode = contentNodes?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var list = new List<Flat>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Walk(PostNode node, string? parent, int depth, int index, Guid? content)
        {
            if (!seen.Add(node.NodeId)) return; // ids are unique in a valid tree; a duplicate is listed once
            var own = byNode is not null && byNode.TryGetValue(node.NodeId, out var id) ? id : content;
            list.Add(new Flat(node, parent, depth, index, own));
            var children = node.Children ?? [];
            for (var i = 0; i < children.Count; i++) Walk(children[i], node.NodeId, depth + 1, i, own);
        }
        Walk(root, null, 0, 0, null);
        return list;
    }

    /// <summary>
    /// Nodes both sides have that moved: under another parent, or out of the longest run of siblings that kept their order.
    /// </summary>
    private static HashSet<string> MovedIds(List<Flat> before, List<Flat> after, Dictionary<string, Flat> beforeIds)
    {
        var moved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var flat in after)
            if (beforeIds.TryGetValue(flat.Node.NodeId, out var old) && old.ParentId != flat.ParentId && flat.ParentId is not null)
                moved.Add(flat.Node.NodeId);
        // Same parent: compare the order of the siblings both sides have under it.
        foreach (var group in after.Where(f => f.ParentId is not null && !moved.Contains(f.Node.NodeId) && beforeIds.ContainsKey(f.Node.NodeId))
                     .GroupBy(f => f.ParentId!))
        {
            var newOrder = group.OrderBy(f => f.Index).Select(f => f.Node.NodeId).ToList();
            var keep = new HashSet<string>(newOrder, StringComparer.Ordinal);
            var oldOrder = before.Where(f => f.ParentId == group.Key && keep.Contains(f.Node.NodeId)).OrderBy(f => f.Index).Select(f => f.Node.NodeId).ToList();
            var stayed = LongestCommon(oldOrder, newOrder);
            foreach (var id in newOrder.Where(id => !stayed.Contains(id))) moved.Add(id);
        }
        return moved;
    }

    private static HashSet<string> LongestCommon(List<string> a, List<string> b)
    {
        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
            for (var j = b.Count - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var kept = new HashSet<string>(StringComparer.Ordinal);
        int x = 0, y = 0;
        while (x < a.Count && y < b.Count)
        {
            if (a[x] == b[y]) { kept.Add(a[x]); x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) x++;
            else y++;
        }
        return kept;
    }

    private static NodeDiff Matched(Flat old, Flat now, bool moved, Func<string, int, DiffField?> fields)
    {
        var field = fields(now.Node.SchemaId, now.Node.SchemaVersion) ?? fields(old.Node.SchemaId, old.Node.SchemaVersion);
        var values = Values(old.Node, now.Node, field);
        var style = Style(old.Node.Style, now.Node.Style);
        var changed = values.Count > 0 || style.Count > 0 || old.Node.SchemaId != now.Node.SchemaId || old.Node.SchemaVersion != now.Node.SchemaVersion;
        return Node(now, changed ? DiffChange.Changed : DiffChange.Unchanged, moved, field,
            old.Node.SchemaVersion != now.Node.SchemaVersion || old.Node.SchemaId != now.Node.SchemaId ? old.Node.SchemaVersion : null,
            moved && old.ParentId != now.ParentId ? old.ParentId : null, values, style);
    }

    private static NodeDiff Added(Flat now, Func<string, int, DiffField?> fields)
    {
        var field = fields(now.Node.SchemaId, now.Node.SchemaVersion);
        return Node(now, DiffChange.Added, false, field, null, null, Values(null, now.Node, field), Style(null, now.Node.Style));
    }

    private static NodeDiff Removed(Flat old, Func<string, int, DiffField?> fields)
    {
        var field = fields(old.Node.SchemaId, old.Node.SchemaVersion);
        return Node(old, DiffChange.Removed, false, field, null, null, Values(old.Node, null, field), Style(old.Node.Style, null));
    }

    private static NodeDiff Node(Flat flat, string change, bool moved, DiffField? field, int? fromVersion, string? fromParent,
        IReadOnlyList<ValueDiff> values, IReadOnlyList<StyleChange> style) =>
        new(flat.Node.NodeId, change, moved, flat.Node.SchemaId, flat.Node.SchemaVersion, fromVersion,
            string.IsNullOrWhiteSpace(field?.Title) ? flat.Node.SchemaId : field!.Title,
            ContentTitles.Of(flat.Node, flat.Node.SchemaId, flat.Node.NodeId, ContentItem.TitleLength),
            flat.ParentId, fromParent, flat.Depth, flat.ContentId, values, style);

    /// <summary>The values that differ between two nodes (all of a node's values when the other side has none).</summary>
    public static IReadOnlyList<ValueDiff> Values(PostNode? before, PostNode? after, DiffField? field)
    {
        var a = Properties(before?.Content);
        var b = Properties(after?.Content);
        var keys = b.Keys.Concat(a.Keys.Where(k => !b.ContainsKey(k))).ToList();
        if (field is not null) // the field's own order first, as editors see the form
        {
            var order = field.Values.Keys.Select((k, i) => (k, i)).ToDictionary(p => p.k, p => p.i, StringComparer.Ordinal);
            keys = [.. keys.OrderBy(k => order.TryGetValue(k, out var i) ? i : int.MaxValue)];
        }
        var diffs = new List<ValueDiff>();
        foreach (var key in keys)
        {
            var had = a.TryGetValue(key, out var x);
            var has = b.TryGetValue(key, out var y);
            var info = field?.Values.GetValueOrDefault(key);
            // The same file ids can still be a change: two publications that pinned other versions of a file (MD2).
            if (had && has && JsonElement.DeepEquals(x, y)
                && (info?.Kind != "Asset" || Assets(x, before, y, after).Count == 0)) continue;
            var change = !had ? DiffChange.Added : !has ? DiffChange.Removed : DiffChange.Changed;
            var kind = info?.Kind ?? Guess(has ? y : x);
            diffs.Add(new ValueDiff(key, string.IsNullOrWhiteSpace(info?.Label) ? key : info!.Label, kind, change,
                had ? x.Clone() : null, has ? y.Clone() : null,
                IsText(kind) ? Texts(had ? x : null, has ? y : null, kind == "RichText") : null,
                kind == "Asset" ? Assets(had ? x : null, before, has ? y : null, after) : null));
        }
        return diffs;
    }

    private static bool IsText(string kind) => kind is "Text" or "RichText";

    private static Dictionary<string, JsonElement> Properties(JsonElement? values)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (values is { ValueKind: JsonValueKind.Object } o)
            foreach (var p in o.EnumerateObject())
                if (p.Name != PostAssetPins.Key) // a publication's pins: shown with the file values they pin
                    map[p.Name] = p.Value;
        return map;
    }

    /// <summary>A value's kind when DynamicFields did not say: text, rich text, a number, a yes/no, or unknown.</summary>
    public static string Guess(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => WordDiff.LooksLikeHtml(value.GetString()) ? "RichText" : "Text",
        JsonValueKind.Number => "Decimal",
        JsonValueKind.True or JsonValueKind.False => "Boolean",
        JsonValueKind.Object when IsLocalized(value) => value.EnumerateObject().Any(p => WordDiff.LooksLikeHtml(p.Value.GetString())) ? "RichText" : "Text",
        _ => "Unknown"
    };

    // A value kept per language: {"ar": "...", "en": "..."} (every member a string).
    private static bool IsLocalized(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Any() &&
        value.EnumerateObject().All(p => p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Null);

    private static IReadOnlyList<TextDiff> Texts(JsonElement? before, JsonElement? after, bool rich)
    {
        if (IsLocalized(before ?? default) || IsLocalized(after ?? default))
        {
            var a = Localized(before);
            var b = Localized(after);
            return [.. b.Keys.Concat(a.Keys.Where(k => !b.ContainsKey(k)))
                .Where(lang => a.GetValueOrDefault(lang) != b.GetValueOrDefault(lang))
                .Select(lang => Text(lang, a.GetValueOrDefault(lang), b.GetValueOrDefault(lang), rich))];
        }
        return [Text(null, Plain(before), Plain(after), rich)];
    }

    private static Dictionary<string, string?> Localized(JsonElement? value)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (value is { ValueKind: JsonValueKind.Object } o)
            foreach (var p in o.EnumerateObject()) map[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
        return map;
    }

    // A string as it is; a list of strings one per line; anything else as JSON.
    private static string? Plain(JsonElement? value) => value switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } s => s.GetString(),
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        { ValueKind: JsonValueKind.Array } list => string.Join('\n', list.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText())),
        { } other => other.GetRawText()
    };

    private static TextDiff Text(string? language, string? before, string? after, bool rich)
    {
        if (!rich) return new TextDiff(language, WordDiff.Compare(before, after), false);
        var a = WordDiff.VisibleText(before);
        var b = WordDiff.VisibleText(after);
        return new TextDiff(language, WordDiff.Compare(a, b), a == b && before != after);
    }

    private static IReadOnlyList<AssetChange> Assets(JsonElement? before, PostNode? beforeNode, JsonElement? after, PostNode? afterNode)
    {
        var a = AssetItems(before, beforeNode);
        var b = AssetItems(after, afterNode);
        var changes = new List<AssetChange>();
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : null;
            var y = i < b.Count ? b[i] : null;
            if (!Same(x, y)) changes.Add(new AssetChange(x, y));
        }
        return changes;
    }

    /// <summary>
    /// The same file with the same texts, and the same version where both sides pin one: a working copy pins none, so
    /// against a publication only another file or other texts are a change.
    /// </summary>
    private static bool Same(AssetRef? x, AssetRef? y) =>
        x is null || y is null
            ? x == y
            : x with { FileVersion = null } == y with { FileVersion = null }
              && (x.FileVersion is null || y.FileVersion is null || x.FileVersion == y.FileVersion);

    private static List<AssetRef> AssetItems(JsonElement? value, PostNode? node)
    {
        if (value is not { } v) return [];
        var items = v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [v];
        var texts = node?.Content;
        return [.. items.Select(i => Asset(i, texts)).OfType<AssetRef>()];
    }

    /// <summary>
    /// An asset value: a Storage item id, or an object with its id (<c>id</c>, <c>fileId</c>, <c>itemId</c> or <c>assetId</c>)
    /// and maybe the file version it pins (<c>fileVersion</c> or <c>version</c>) and its own texts. Texts it lacks come from
    /// the node's values (<see cref="CaptionKeys"/>, <see cref="AltKeys"/>, <see cref="CreditKeys"/>).
    /// </summary>
    public static AssetRef? Asset(JsonElement value, JsonElement? nodeValues)
    {
        string? id = null;
        int? version = null;
        JsonElement? own = null;
        if (value.ValueKind == JsonValueKind.String)
        {
            id = value.GetString();
            if (id is { Length: > 0 }) version = PostAssetPins.VersionOf(nodeValues, id); // pinned at publish (MD2)
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            own = value;
            id = FirstText(value, ["id", "fileId", "itemId", "assetId"]);
            foreach (var key in new[] { "fileVersion", "version" })
                if (value.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var number)) { version = number; break; }
        }
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (WithdrawnAssets.ItemOf(value) is not null)
            return new AssetRef(id, null, null, null, null) { Withdrawn = FirstText(value.GetProperty(WithdrawnAssets.Key), ["reason"]) ?? "" };
        string? TextOf(string[] keys) => (own is { } o ? FirstText(o, keys) : null) ?? (nodeValues is { } nv ? FirstText(nv, keys) : null);
        return new AssetRef(id, version, TextOf(CaptionKeys), TextOf(AltKeys), TextOf(CreditKeys));
    }

    private static string? FirstText(JsonElement values, string[] keys)
    {
        if (values.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in values.EnumerateObject())
            if (keys.Any(k => string.Equals(k, p.Name, StringComparison.OrdinalIgnoreCase)))
            {
                if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString())) return p.Value.GetString();
                if (IsLocalized(p.Value) && p.Value.EnumerateObject().Select(l => l.Value.GetString()).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) is { } any)
                    return any;
            }
        return null;
    }

    /// <summary>Style values that differ, by dotted path (objects are walked; a list is one value).</summary>
    public static IReadOnlyList<StyleChange> Style(JsonElement? before, JsonElement? after)
    {
        var a = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var b = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        Leaves(before, "", a);
        Leaves(after, "", b);
        var changes = new List<StyleChange>();
        foreach (var path in b.Keys.Concat(a.Keys.Where(k => !b.ContainsKey(k))))
        {
            var had = a.TryGetValue(path, out var x);
            var has = b.TryGetValue(path, out var y);
            if (had && has && JsonElement.DeepEquals(x, y)) continue;
            changes.Add(new StyleChange(path, !had ? DiffChange.Added : !has ? DiffChange.Removed : DiffChange.Changed,
                had ? x.Clone() : null, has ? y.Clone() : null));
        }
        return changes;
    }

    private static void Leaves(JsonElement? value, string prefix, Dictionary<string, JsonElement> into)
    {
        if (value is not { } v || v.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return;
        if (v.ValueKind != JsonValueKind.Object)
        {
            if (prefix.Length > 0) into[prefix] = v;
            return;
        }
        foreach (var p in v.EnumerateObject()) Leaves(p.Value, prefix.Length == 0 ? p.Name : $"{prefix}.{p.Name}", into);
    }

    private sealed record Flat(PostNode Node, string? ParentId, int Depth, int Index, Guid? ContentId);
}
