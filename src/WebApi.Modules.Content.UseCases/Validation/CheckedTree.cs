using System.Text.Json;
using soft.square.net.Content.Contracts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Validation;

/// <summary>
/// What DynamicFields last checked of a post's tree (proposal #24, partial validate): the root's field version and the
/// content hash of each subtree (DynamicFields' <c>ContentHash</c>), kept on the post
/// (<see cref="Core.PostAggregate.Post.CheckedTreeJson"/>). The next check sends a subtree with one of these hashes as a
/// stub. Content never reads the hashes itself: only the validator does.
/// </summary>
public sealed record CheckedTree(int SchemaVersion, IReadOnlyList<string> Hashes)
{
    /// <summary>The most hashes kept: a tree larger than this keeps none (its next check is a full one).</summary>
    public const int MaxHashes = 5000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The checked tree in <paramref name="json"/>; null when there is none or it cannot be read (a full check then).</summary>
    public static CheckedTree? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<CheckedTree>(json, Json) is { Hashes: not null } tree ? tree : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// A whole-tree check's answer: its problems, and what to keep as the post's next <see cref="CheckedTree"/> (null to keep
/// none, for example when DynamicFields cannot check partially).
/// </summary>
public sealed record TreeCheck(IReadOnlyList<ContentProblem> Problems, CheckedTree? Checked);
