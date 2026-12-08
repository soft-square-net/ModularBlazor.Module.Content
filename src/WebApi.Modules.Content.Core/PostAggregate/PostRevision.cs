using soft.square.net.WebApi.Modules.Content.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// One revision of a post (append-only, never rewritten): a snapshot of its document when its title, root values or the
/// arrangement of its contents changed (<see cref="Working"/>), or of what readers got when it was published
/// (<see cref="Published"/>, with the content revisions it pinned). The contents' own values have their own revisions
/// (<c>ContentRevision</c>); the snapshot's document holds them as they were, so two post revisions compare as a whole.
/// </summary>
public sealed class PostRevision : EntityBase<int>
{
    public const string Working = "working", Published = "published";
    public const int ActionLength = 64;

    private PostRevision() { } // EF Core

    internal PostRevision(int revision, string kind, string by, string action, PostState state, DateTimeOffset at, string title,
        PostDocument document, string? contentsJson, string? pinsJson)
    {
        Revision = revision;
        Kind = kind;
        By = by;
        Action = action.Length > ActionLength ? action[..ActionLength] : action;
        State = state;
        At = at;
        Title = title;
        SchemaId = document.SchemaId;
        SchemaVersion = document.SchemaVersion;
        DocumentJson = JsonSerializer.Serialize(document, PostJson.Options);
        ContentsJson = contentsJson;
        PinsJson = pinsJson;
    }

    public int PostId { get; private set; }
    public int Revision { get; private set; }
    /// <summary><see cref="Working"/> or <see cref="Published"/>.</summary>
    public string Kind { get; private set; } = Working;
    public string By { get; private set; } = "";
    /// <summary>The history action that made it (<c>created</c>, <c>edited</c>, <c>published</c>, <c>restored</c>...).</summary>
    public string Action { get; private set; } = "";
    /// <summary>The post's state right after the change.</summary>
    public PostState State { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string Title { get; private set; } = "";
    public string SchemaId { get; private set; } = "";
    public int SchemaVersion { get; private set; }
    /// <summary>The document (root and contents, as assembled then; a publication's is the published one).</summary>
    public string DocumentJson { get; private set; } = "{}";
    /// <summary>The post's content references then (<see cref="ContentRef"/> list), null when they were not loaded.</summary>
    public string? ContentsJson { get; private set; }
    /// <summary>A publication's pinned content revisions (<see cref="PublishedPin"/> list).</summary>
    public string? PinsJson { get; private set; }

    public PostDocument Document =>
        JsonSerializer.Deserialize<PostDocument>(DocumentJson, PostJson.Options) ?? throw new DomainException(Texts.T("A post revision has an invalid document."));

    public IReadOnlyList<ContentRef>? Contents =>
        string.IsNullOrWhiteSpace(ContentsJson) ? null : JsonSerializer.Deserialize<List<ContentRef>>(ContentsJson, PostJson.Options);

    public IReadOnlyList<PublishedPin> Pins =>
        string.IsNullOrWhiteSpace(PinsJson) ? [] : JsonSerializer.Deserialize<List<PublishedPin>>(PinsJson, PostJson.Options) ?? [];

    /// <summary>
    /// What a working revision is taken for: the title, the root (field, version, values, style) and the shape of the
    /// contents (node ids, nesting). Content values are left out: they have revisions of their own.
    /// </summary>
    public static string KeyOf(string title, PostDocument document)
    {
        var shape = new StringBuilder();
        void Walk(IReadOnlyList<PostNode>? nodes)
        {
            shape.Append('[');
            foreach (var node in nodes ?? []) { shape.Append(node.NodeId).Append(':'); Walk(node.Children); shape.Append(','); }
            shape.Append(']');
        }
        Walk(document.Children);
        var text = string.Join('\u001f', title, document.SchemaId, document.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            document.Content.GetRawText(), document.Style.GetRawText(), shape.ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
