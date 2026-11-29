using System.Security.Cryptography;
using System.Text;

namespace soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;

/// <summary>
/// A workflow command Content carried out, written in the same save as its change. It makes a repeated command harmless
/// (one row per post and command id), and keeps who did what: the run, the engine that sent it and, for a person's decision,
/// the person and the task they answered. Append-only.
/// </summary>
public sealed class WorkflowCommandRecord : EntityBase<int>, ITenantOwned
{
    public const int MaxIdLength = 128;
    public const int HashLength = 64;
    public const int TypeLength = 32;
    public const int StateLength = 64;
    public const int UserLength = 256;

    private WorkflowCommandRecord() { } // EF Core

    public WorkflowCommandRecord(int postId, string commandId, string requestHash, string runId, string type, Guid? contentId,
        string sentBy, string? decidedBy, string? taskId, DateTimeOffset at)
    {
        PostId = postId;
        CommandKey = Hash(commandId);
        RequestHash = requestHash;
        RunId = runId;
        Type = type;
        ContentId = contentId;
        SentBy = sentBy;
        DecidedBy = decidedBy;
        TaskId = taskId;
        At = at;
    }

    public string TenantId { get; set; } = "";
    public int PostId { get; private set; }
    /// <summary>The hash of the command id the engine chose (ids differ in case, which some engines' indexes ignore).</summary>
    public string CommandKey { get; private set; } = "";
    /// <summary>The hash of the whole command: the same id with another command is refused.</summary>
    public string RequestHash { get; private set; } = "";
    public string RunId { get; private set; } = "";
    public string Type { get; private set; } = "";
    /// <summary>The content the command was about; null when it was about the post.</summary>
    public Guid? ContentId { get; private set; }
    public string SentBy { get; private set; } = "";
    public string? DecidedBy { get; private set; }
    public string? TaskId { get; private set; }
    public DateTimeOffset At { get; private set; }

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
