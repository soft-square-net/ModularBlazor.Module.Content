namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// Raised by <see cref="Post"/> when its review changes as a work item (<c>content:post-review:{postId}</c>): a reviewer was
/// assigned (also another one while in review), or the post left review. A handler adds
/// <c>content.work-item-assigned.v1</c> or <c>content.work-item-state-changed.v1</c> to the outbox of the same save.
/// </summary>
/// <param name="Assigned">A reviewer got it; false: the post left review.</param>
/// <param name="State">The post's state after the change; the publisher maps it to the work item's state.</param>
/// <param name="AssigneeId">The reviewer: the one now in review, or the one who had it when it left review.</param>
public sealed record PostReviewChanged(bool Assigned, int PostId, string Title, PostState State, PostState PreviousState,
    string AssigneeId, string? PreviousAssigneeId, Guid? UnitId, string? UnitPath) : IDomainEvent;
