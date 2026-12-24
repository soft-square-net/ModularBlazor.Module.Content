namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// What happened to a correction asked for on a published post: <see cref="Closed"/> without an answer, because the post was
/// published again or taken down.
/// </summary>
public enum PostCorrectionStatus { Asked, Answered, Closed }

/// <summary>
/// Raised by <see cref="Post"/> when its owner asks for a correction, and when that request is no longer open. A handler puts
/// it to whoever may publish the post as a decision (<c>content:decision:correction-{postId}</c>), in the same save.
/// </summary>
/// <param name="Scopes">The post's scopes: who may publish in one of them may answer.</param>
public sealed record PostCorrectionChanged(PostCorrectionStatus Status, int PostId, string Title, string OwnerId,
    IReadOnlyCollection<string> Scopes, Guid? UnitId, string? UnitPath) : IDomainEvent;
