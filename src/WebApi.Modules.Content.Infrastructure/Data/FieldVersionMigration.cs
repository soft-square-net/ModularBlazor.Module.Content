using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data;

/// <summary>
/// A field-version migration (proposal #22) of one post or one shared content: every node of the field, wherever it sits
/// in the tree, moved through the field's published specs (<see cref="FieldMigration.ApplyTree"/>: v1 to v2 to v3 …) and,
/// when any node moved, stored with a revision (<see cref="Post.MigrateFields"/>, <see cref="ContentItem.MigrateFields"/>).
/// A post's translations follow the keys (<see cref="FieldMigration.MigratedKey"/>). Pure but for the aggregate it changes:
/// the same values and specs always give the same result, and a migrated node is at the new version, so a second run
/// moves nothing.
/// <para>A step that wraps children (<c>wrap</c>: the body upgrade) is not applied here; the body migration
/// (<see cref="BodyMigration"/>) does that, with the contents it makes. A node below such a step stays where it is.</para>
/// </summary>
public static class FieldVersionMigration
{
    /// <summary>What a migration of one post or content did: how many nodes moved, and the warnings.</summary>
    public sealed record Outcome(int Nodes, IReadOnlyList<ContentIssue> Warnings)
    {
        public static Outcome None { get; } = new(0, []);
    }

    /// <summary>Whether a step wraps children (left to the body migration).</summary>
    public static bool Wraps(FieldMigrationStep step) => step.Spec.Ops.Any(o => o?.Op == MigrationOps.Wrap);

    /// <summary>The steps this migration applies: those that do not wrap.</summary>
    public static IReadOnlyList<FieldMigrationStep> Applicable(IEnumerable<FieldMigrationStep> steps) => [.. steps.Where(s => !Wraps(s))];

    /// <summary>The steps by the version they start from, as <see cref="FieldMigration.ApplyTree"/> chains them.</summary>
    public static IReadOnlyDictionary<int, FieldMigrationStep> ByFrom(IEnumerable<FieldMigrationStep> steps)
    {
        var byFrom = new Dictionary<int, FieldMigrationStep>();
        foreach (var step in steps.Where(s => s.Spec is not null && s.Version > s.Spec.FromVersion).OrderBy(s => s.Version))
            byFrom.TryAdd(step.Spec.FromVersion, step);
        return byFrom;
    }

    /// <summary>The steps a node made with <paramref name="version"/> goes through, in order.</summary>
    public static IReadOnlyList<FieldMigrationStep> Chain(IReadOnlyDictionary<int, FieldMigrationStep> byFrom, int version)
    {
        List<FieldMigrationStep> chain = [];
        while (chain.Count <= byFrom.Count && byFrom.TryGetValue(version, out var step))
        {
            chain.Add(step);
            version = step.Version;
        }
        return chain;
    }

    /// <summary>
    /// Migrates the post's working document (its root and the contents it holds as assembled) and its working translations.
    /// The live version is not touched. Returns what moved; the post is changed only when something did.
    /// </summary>
    public static Outcome MigratePost(Post post, string field, IReadOnlyList<FieldMigrationStep> steps, DateTimeOffset now)
    {
        var document = post.Working;
        var applicable = Applicable(steps);
        var root = DynamicFieldsContentValidator.Tree(document);
        var result = FieldMigration.ApplyTree(root, field, applicable);
        if (result.Nodes == 0) return Outcome.None;

        var byFrom = ByFrom(applicable);
        var chains = new Dictionary<string, IReadOnlyList<FieldMigrationStep>>(StringComparer.Ordinal);
        void Collect(ContentNode node, bool isRoot)
        {
            if (node.Field == field && Chain(byFrom, node.FieldVersion) is { Count: > 0 } chain)
                chains[isRoot ? PostTranslationRules.RootId : node.NodeId ?? ""] = chain;
            foreach (var child in node.Children ?? []) if (child is not null) Collect(child, false);
        }
        Collect(root, true);

        var migrated = document with
        {
            SchemaVersion = result.Root.FieldVersion,
            Content = result.Root.Content,
            Style = result.Root.Style,
            Children = Zip(document.Children, result.Root.Children)
        };
        var translations = post.Translations.Select(t => Remap(t, chains)).ToList();
        post.MigrateFields(migrated, translations, Detail(field, result.Nodes, applicable), now);
        return new Outcome(result.Nodes, result.Report.Warnings);
    }

    /// <summary>Migrates a shared content's current values (a new revision when any node moved).</summary>
    public static Outcome MigrateContent(ContentItem content, string field, IReadOnlyList<FieldMigrationStep> steps, DateTimeOffset now)
    {
        var node = content.Node;
        var applicable = Applicable(steps);
        var result = FieldMigration.ApplyTree(Wire(node), field, applicable);
        if (result.Nodes == 0) return Outcome.None;
        var values = Merge(node, result.Root);
        content.MigrateFields(values, Detail(field, result.Nodes, applicable), now);
        return new Outcome(result.Nodes, result.Report.Warnings);
    }

    /// <summary>A node's wire form (a content's own node, with its nested nodes).</summary>
    public static ContentNode Wire(PostNode node) =>
        new(node.SchemaId, node.SchemaVersion, node.Content, node.Style, [.. (node.Children ?? []).Select(Wire)], node.NodeId);

    /// <summary>
    /// A translation with the keys of migrated nodes where the specs put them: a key renamed or moved to the top follows;
    /// a dropped, split or nested one goes (its source is no longer one text). Two keys landing on one keep the first.
    /// </summary>
    public static PostTranslation Remap(PostTranslation translation, IReadOnlyDictionary<string, IReadOnlyList<FieldMigrationStep>> chains)
    {
        if (!translation.Nodes.Keys.Any(chains.ContainsKey)) return translation;
        var nodes = new Dictionary<string, IReadOnlyDictionary<string, TranslatedText>>(StringComparer.Ordinal);
        foreach (var (nodeId, values) in translation.Nodes)
        {
            if (!chains.TryGetValue(nodeId, out var chain))
            {
                nodes[nodeId] = values;
                continue;
            }
            var moved = new Dictionary<string, TranslatedText>(StringComparer.Ordinal);
            foreach (var (key, value) in values)
            {
                string? to = key;
                foreach (var step in chain)
                {
                    if (to is null) break;
                    to = FieldMigration.MigratedKey(step.Spec, to);
                }
                if (to is not null) moved.TryAdd(to, value);
            }
            nodes[nodeId] = moved;
        }
        return translation with { Nodes = nodes };
    }

    private static string Detail(string field, int nodes, IReadOnlyList<FieldMigrationStep> steps) =>
        $"{field}: {nodes} node(s) to version {(steps.Count == 0 ? 0 : steps.Max(s => s.Version))}";

    /// <summary>The migrated values on the stored nodes: the tree's shape is the same (no wrap), so node by node.</summary>
    private static PostNode Merge(PostNode stored, ContentNode migrated) =>
        stored with
        {
            SchemaVersion = migrated.FieldVersion,
            Content = migrated.Content,
            Style = migrated.Style,
            Children = Zip(stored.Children, migrated.Children)
        };

    private static IReadOnlyList<PostNode> Zip(IReadOnlyList<PostNode>? stored, IReadOnlyList<ContentNode>? migrated)
    {
        var nodes = stored ?? [];
        if (migrated is null || migrated.Count != nodes.Count)
            throw new InvalidOperationException("A field migration changed the shape of a tree it may not change.");
        return [.. nodes.Select((n, i) => Merge(n, migrated[i]))];
    }
}
