using soft.square.net.WebApi.Modules.Content.Core;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts;

/// <summary>
/// Who may move work between people: a post's accept, assign, transfer and return, and a content's assign. While
/// <see cref="NewsroomOptions.WorkflowOwnsAssignment"/> is off, each step keeps its own rule (the manual desk flow). While
/// it is on:
/// <list type="bullet">
/// <item>work of a post the newsroom workflow is working on (<see cref="Post.IsWorkflowManaged"/>) is the workflow's alone:
/// the caller needs <c>content.unit.assign</c> on the scopes, and that replaces the step's own rule;</item>
/// <item>other work is assigned by hand under the step's own rule, or by a holder of <c>content.unit.assign</c> (the
/// workflow may run before this module has heard of its project).</item>
/// </list>
/// One exception: a post the workflow is working on may also be returned by people, because a return is a review decision,
/// not an assignment (<see cref="RequireReturnAsync"/>).
/// The aggregates' rules apply either way.
/// </summary>
public sealed class AssignmentRights(PostAccess access, IOptions<ContentOptions> options)
{
    /// <summary>The setting: the newsroom workflow assigns the work of its posts.</summary>
    public bool WorkflowOwns => options.Value.Newsroom.WorkflowOwnsAssignment;

    public Task<Result> RequireAsync(Post post, Func<Task<Result>> manual, CancellationToken ct) =>
        RequireAsync(post.IsWorkflowManaged, post.Scopes, manual, ct);

    public Task<Result> RequireAcceptAsync(Post post, CancellationToken ct) =>
        RequireAsync(post, () => access.RequireAsync(ContentPermissions.Accept, post.Scopes, "accept submissions in this category now", ct), ct);

    public Task<Result> RequireAssignAsync(Post post, CancellationToken ct) =>
        RequireAsync(post, () => access.RequireAsync(ContentPermissions.Assign, post.Scopes, "assign reviewers in this category now", ct), ct);

    /// <summary>
    /// Who may return a post. On a post the workflow is working on (the setting on): its assigned reviewer while they hold
    /// <c>content.review</c> on it, a holder of <c>content.return</c>, or the workflow (<c>content.unit.assign</c>). On any
    /// other post the general rule: <c>content.return</c>, and with the setting on also <c>content.unit.assign</c>.
    /// </summary>
    public async Task<Result> RequireReturnAsync(Post post, CancellationToken ct)
    {
        if (!WorkflowOwns || !post.IsWorkflowManaged)
            return await RequireAsync(post,
                () => access.RequireAsync(ContentPermissions.Return, post.Scopes, "send posts back in this category now", ct), ct);
        if (post.AssigneeId == access.Me && await access.HasAsync(ContentPermissions.Review, post.Scopes, ct)) return Result.Success();
        if (await access.HasAsync(ContentPermissions.Return, post.Scopes, ct)
            || await access.HasAsync(ContentPermissions.UnitAssign, post.Scopes, ct))
            return Result.Success();
        return Result.Forbidden(Texts.T("You may not send this post back: the newsroom workflow works on it, so only its assigned reviewer ")
            + Texts.T("({0}), or a holder of {1} or {2}, may.", ContentPermissions.Review, ContentPermissions.Return, ContentPermissions.UnitAssign));
    }

    public async Task<Result> RequireAsync(bool workflowManaged, IReadOnlyCollection<string> scopes, Func<Task<Result>> manual,
        CancellationToken ct)
    {
        if (!WorkflowOwns) return await manual();
        if (workflowManaged)
            return await access.RequireAsync(ContentPermissions.UnitAssign, scopes, "do this: the newsroom workflow assigns the work here", ct);
        return await access.HasAsync(ContentPermissions.UnitAssign, scopes, ct) ? Result.Success() : await manual();
    }
}
