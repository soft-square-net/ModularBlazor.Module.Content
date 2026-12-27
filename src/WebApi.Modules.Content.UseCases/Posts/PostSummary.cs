using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>A row of a Post list. <see cref="CategoryId"/> is the primary category; <see cref="UnitId"/> the post's unit, if any.</summary>
public sealed record PostSummary(int Id, string PostKind, string PressId, string CategoryId, string Title, string OwnerId, PostState State, int Version,
    DateTimeOffset? AcceptedAt, string? AcceptedShiftId,
    string? AssigneeId, DateTimeOffset? SubmittedAt, DateTimeOffset? ScheduledFor, string? TransferredFromShift, DateTimeOffset UpdatedAt, Guid? UnitId)
{
    /// <summary>The correction its owner asked for, waiting or declined; null when none is.</summary>
    public PostCorrectionDto? Correction { get; init; }

    /// <summary>
    /// A published version is online now. <see cref="State"/> alone does not say: a desk edit of a live post and an unpublished
    /// post are both "awaiting desk reapproval", but only the first is still on the site.
    /// </summary>
    public bool Live { get; init; }
}

/// <summary>
/// A correction the owner of a published post asked for. It waits for the desk while <see cref="DeclinedAt"/> is null; a
/// declined one says why in <see cref="Answer"/>. An accepted one is gone: the post is back with its owner.
/// </summary>
public sealed record PostCorrectionDto(DateTimeOffset AskedAt, string Note, DateTimeOffset? DeclinedAt, string? Answer);
