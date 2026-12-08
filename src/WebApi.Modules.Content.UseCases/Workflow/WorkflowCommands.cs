using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using System.Text.Json;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Runs;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.WorkflowAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

/// <summary>The types of a <see cref="WorkflowCommand"/>.</summary>
public static class WorkflowCommandTypes
{
    public const string BindRun = "bind-run";
    public const string SetState = "set-state";
    public const string MarkProcessed = "mark-processed";
    public const string Assign = "assign";
    public const string FileInUnit = "file-in-unit";
    public const string Schedule = "schedule";
    public const string Publish = "publish";
    public const string Unschedule = "unschedule";
    public const string Unpublish = "unpublish";
    public const string ReleaseLocks = "release-locks";

    public static IReadOnlyList<string> All { get; } =
        [BindRun, SetState, MarkProcessed, Assign, FileInUnit, Schedule, Publish, Unschedule, Unpublish, ReleaseLocks];

    /// <summary>These always carry out a person's decision.</summary>
    public static IReadOnlyList<string> NeedDecision { get; } = [SetState, Schedule, Unschedule, Unpublish];
    /// <summary>These may: <see cref="Assign"/> chosen by a person, <see cref="Publish"/> decided now,
    /// <see cref="MarkProcessed"/> handed in by the owner.</summary>
    public static IReadOnlyList<string> MayHaveDecision { get; } = [Assign, Publish, MarkProcessed];
    /// <summary>These may name a content of the post instead of the post.</summary>
    public static IReadOnlyList<string> MayTargetContent { get; } = [Assign, FileInUnit];
    /// <summary>What a run may still do once it is over (its NewsRoom project killed or finished): take things back.</summary>
    public static IReadOnlyList<string> AfterEnd { get; } = [Unschedule, Unpublish, ReleaseLocks];

    /// <summary>The states <see cref="SetState"/> takes.</summary>
    public static IReadOnlyList<string> States { get; } = ["submitted", "accepted", "approved", "returned"];
}

/// <summary>
/// The person whose decision a command carries out, and the task they answered. The engine takes both from the answered
/// task, never from a workflow's inputs.
/// </summary>
public sealed record WorkflowDecision(string UserId, string TaskId);

/// <summary>One command of a workflow run (the body of <c>POST /posts/{id}/workflow/commands</c>).</summary>
/// <param name="CommandId">The engine's id for this command: sending it again changes nothing.</param>
/// <param name="ExpectedVersion">The version of the post, or of the content when <paramref name="ContentId"/> is named.</param>
/// <param name="Decision">Whose decision it carries out; their right is checked as if they took the step themselves.</param>
public sealed record WorkflowCommand(string CommandId, string RunId, string PressId, string Type, int ExpectedVersion,
    Guid? ContentId = null, WorkflowDecision? Decision = null, Guid? ProjectId = null, string? State = null,
    string? AssigneeId = null, Guid? UnitId = null, DateTimeOffset? PublishAt = null, DateTimeOffset? DueAt = null,
    string? Reason = null, string? Note = null, string? OverrideReason = null);

/// <summary>
/// The post (and the content, when the command named one) after a command. <see cref="Replayed"/>: Content had already
/// carried it out; the values are those of now.
/// </summary>
public sealed record WorkflowCommandResult(int PostId, int Version, PostState State, Guid? ContentId, int? ContentVersion,
    string? Stage, bool Replayed);

public sealed record RunWorkflowCommand(int PostId, WorkflowCommand Command) : ICommand<Result<WorkflowCommandResult>>;

/// <summary>
/// The one way a workflow run changes the post it is bound to. Only the workflow engine's service client sends commands
/// (its user id is <c>Content:Workflow:ServiceSubject</c>, and it holds <c>content.unit.assign</c> on the scopes), and only
/// for its own run and the post's press. A command that carries out a person's decision checks that person's right on the
/// post as it is now, as if they took the step. Without one the engine may only bind its run, file, assign, report
/// progress (but never take a post from an owner who may still edit it), publish a post whose scheduled time has come,
/// and release its run's locks. Each command is recorded in the
/// same save as its change.
/// </summary>
public sealed class RunWorkflowCommandHandler(IRepository<Post> posts, IContentStore store, PostAccess access, WorkflowSwitch workflow,
    IOptions<ContentOptions> options, DeskPublishing desk, PostKindRules kinds, ContentValidation validation, PostContents contents,
    ContentPipelines pipelines, UnitRules units, ContentEventPublisher events, ReviewShifts shifts, AssignmentRights rights,
    PublishGate gate)
    : ICommandHandler<RunWorkflowCommand, Result<WorkflowCommandResult>>
{
    public async ValueTask<Result<WorkflowCommandResult>> Handle(RunWorkflowCommand request, CancellationToken ct)
    {
        var command = request.Command;
        if (Shape(command) is { } problem) return Result<WorkflowCommandResult>.Invalid(new ValidationError(problem));

        // Who is sending, before anything about the post is read.
        var engine = options.Value.Workflow.ServiceSubject;
        if (string.IsNullOrWhiteSpace(engine) || !string.Equals(access.Me, engine, StringComparison.Ordinal))
            return Result<WorkflowCommandResult>.Forbidden(Texts.T("Only the workflow engine sends workflow commands."));
        if (command.Decision is { } by && string.Equals(by.UserId, engine, StringComparison.Ordinal))
            return Result<WorkflowCommandResult>.Invalid(new ValidationError(Texts.T("A decision is a person's, never the engine's own.")));
        if (!await workflow.OnAsync(ct))
            return Result<WorkflowCommandResult>.Conflict(Texts.T("The workflow commands are switched off for this tenant."));

        var post = await posts.FirstOrDefaultAsync(new PostByIdSpec(request.PostId), ct);
        if (post is null) return Result<WorkflowCommandResult>.NotFound(Texts.T("Post {0} was not found.", request.PostId));
        var may = await access.RequireAsync(ContentPermissions.UnitAssign, post.Scopes, "send workflow commands for this post", ct);
        if (!may.IsSuccess) return may.As<WorkflowCommandResult>();

        if (post.RunId is not null && !string.Equals(post.RunId, command.RunId, StringComparison.Ordinal))
            return Result<WorkflowCommandResult>.Forbidden(Texts.T("Post {0} belongs to another workflow run.", post.Id));
        if (post.RunId is null && command.Type != WorkflowCommandTypes.BindRun)
            return Result<WorkflowCommandResult>.Forbidden(Texts.T("Post {0} is not bound to this workflow run.", post.Id));
        if (!string.Equals(post.PressId, command.PressId, StringComparison.Ordinal))
            return Result<WorkflowCommandResult>.Forbidden(Texts.T("Post {0} is not of press '{1}'.", post.Id, command.PressId));

        var hash = WorkflowCommandRecord.Hash(JsonSerializer.Serialize(command, ContentJson.Options));
        if (await store.CommandAsync(post.Id, WorkflowCommandRecord.Hash(command.CommandId), ct) is { } done)
            return done.RequestHash == hash
                ? await ResultAsync(post, command.ContentId, replayed: true, ct)
                : Result<WorkflowCommandResult>.Conflict(Texts.T("Command '{0}' was already used for something else.", command.CommandId));
        // The same run bound again under another command id: nothing to do, and no version to compare.
        if (command.Type == WorkflowCommandTypes.BindRun && post.RunId is not null && post.RunProjectId == command.ProjectId)
            return await ResultAsync(post, null, replayed: true, ct);
        if (post.IsRunOver && !WorkflowCommandTypes.AfterEnd.Contains(command.Type))
            return Result<WorkflowCommandResult>.Conflict(
                Texts.T("The run is over (its NewsRoom project was killed or finished): it may only take things back."));

        ContentItem? content = null;
        if (command.ContentId is { } contentId)
        {
            if (post.ContentLinks.All(l => l.ContentId != contentId))
                return Result<WorkflowCommandResult>.Forbidden(Texts.T("Post {0} does not use content {1}.", post.Id, contentId));
            content = (await store.ContentsAsync([contentId], ct)).FirstOrDefault();
            if (content is null || !string.Equals(content.PressId, post.PressId, StringComparison.Ordinal))
                return Result<WorkflowCommandResult>.Forbidden(Texts.T("Content {0} is not of post {1}'s press.", contentId, post.Id));
            var onContent = await access.RequireAsync(ContentPermissions.UnitAssign, content.Scopes, "send workflow commands for this content", ct);
            if (!onContent.IsSuccess) return onContent.As<WorkflowCommandResult>();
        }

        var version = content?.Version ?? post.Version;
        if (version != command.ExpectedVersion)
            return Result<WorkflowCommandResult>.Conflict(
                Texts.T("The {0} is at version {1}, not {2}; read it and try again.", (content is null ? "post" : "content"), version, command.ExpectedVersion));

        var applied = content is null ? await ApplyAsync(post, command, ct) : await ApplyAsync(content, command, ct);
        if (!applied.IsSuccess) return applied.As<WorkflowCommandResult>();

        var record = new WorkflowCommandRecord(post.Id, command.CommandId, hash, command.RunId, command.Type, content?.Id, access.Me,
            command.Decision?.UserId, command.Decision?.TaskId, access.Now);
        // One save: the change and its record, or neither.
        if (!await store.SaveCommandAsync(record, ct))
            return Result<WorkflowCommandResult>.Conflict(Texts.T("Command '{0}' is being carried out; send it again.", command.CommandId));
        return await ResultAsync(post, command.ContentId, replayed: false, ct);
    }

    /// <summary>What is wrong with the command itself, before anything is read.</summary>
    private static string? Shape(WorkflowCommand? c)
    {
        if (c is null) return "Send a command.";
        if (!RunRecordRef.IsSafeId(c.CommandId)) return "commandId: 1 to 128 letters, digits, '-', '_', '.' or ':'.";
        if (!RunRecordRef.IsSafeId(c.RunId)) return "runId: 1 to 128 letters, digits, '-', '_', '.' or ':'.";
        if (string.IsNullOrWhiteSpace(c.PressId)) return "pressId is required.";
        if (!WorkflowCommandTypes.All.Contains(c.Type)) return $"type is one of: {string.Join(", ", WorkflowCommandTypes.All)}.";
        if (c.ContentId is not null && !WorkflowCommandTypes.MayTargetContent.Contains(c.Type)) return $"'{c.Type}' is about the post, not a content.";
        if (c.DueAt is not null && c.ContentId is null) return "dueAt is the deadline of a content's task: name the content.";
        if (c.Decision is { } decision && (string.IsNullOrWhiteSpace(decision.UserId) || decision.UserId.Length > WorkflowCommandRecord.UserLength
                                           || !RunRecordRef.IsSafeId(decision.TaskId)))
            return "A decision names the person (userId) and the task they answered (taskId).";
        if (c.Decision is null && WorkflowCommandTypes.NeedDecision.Contains(c.Type)) return $"'{c.Type}' carries out a person's decision: send it.";
        if (c.Decision is not null && !WorkflowCommandTypes.NeedDecision.Contains(c.Type) && !WorkflowCommandTypes.MayHaveDecision.Contains(c.Type))
            return $"'{c.Type}' is the workflow's own step: it takes no decision.";
        if (c.Type == WorkflowCommandTypes.SetState && !WorkflowCommandTypes.States.Contains(c.State ?? ""))
            return $"state is one of: {string.Join(", ", WorkflowCommandTypes.States)}.";
        if (c.Type == WorkflowCommandTypes.BindRun && (c.ProjectId is null || c.ProjectId == Guid.Empty)) return "bind-run names the NewsRoom projectId.";
        if (c.Type == WorkflowCommandTypes.Schedule && c.PublishAt is null) return "schedule names publishAt.";
        if (c.AssigneeId is { Length: > WorkflowCommandRecord.UserLength }) return "assigneeId is too long.";
        if (c.Type == WorkflowCommandTypes.Unpublish && c.Reason is not (null or PostRemovalReasons.Unpublished or PostRemovalReasons.Takedown))
            return $"reason is '{PostRemovalReasons.Unpublished}' or '{PostRemovalReasons.Takedown}'.";
        if (c.OverrideReason is not null && c.Type is not (WorkflowCommandTypes.Publish or WorkflowCommandTypes.Schedule))
            return "overrideReason is only for publish and schedule.";
        if (c.OverrideReason is not null && c.Decision is null)
            return "overrideReason needs a person's decision: only a person overrides the publish checks.";
        if (c.Note?.Length > Post.MaxNote || c.Reason?.Length > Post.MaxNote) return $"A note or reason is at most {Post.MaxNote} characters.";
        return null;
    }

    /// <summary>The commands about the post.</summary>
    private async Task<Result> ApplyAsync(Post post, WorkflowCommand command, CancellationToken ct)
    {
        var now = access.Now;
        var actor = command.Decision?.UserId ?? access.Me;
        switch (command.Type)
        {
            case WorkflowCommandTypes.BindRun:
                post.BindRun(access.Me, command.RunId, command.ProjectId!.Value, now);
                return Result.Success();

            case WorkflowCommandTypes.SetState:
                return await SetStateAsync(post, command, ct);

            case WorkflowCommandTypes.MarkProcessed:
            {
                var pipeline = await pipelines.CurrentAsync(ct);
                var items = await contents.LoadAsync(post, ct);
                var open = post.ContentLinks.Count(link => link.Required
                    && (!items.TryGetValue(link.ContentId, out var item)
                        || (item.AcceptedRevision is null && ContentPipelines.StageOf(pipeline, item).Kind == StageKind.Work)));
                if (open > 0) return Result.Conflict(Texts.T("{0} required content(s) of post {1} have not been handed in yet.", open, post.Id));
                var handedIn = MayMarkProcessed(post, command.Decision);
                if (!handedIn.IsSuccess) return handedIn;
                post.MarkProcessed(actor, now);
                return Result.Success();
            }

            case WorkflowCommandTypes.Assign:
            {
                var allowed = await MayAssignReviewerAsync(post, command.Decision, ct);
                if (!allowed.IsSuccess) return allowed;
                if (string.IsNullOrWhiteSpace(command.AssigneeId))
                {
                    post.Transfer(actor, null, now); // back to the review queue
                    return Result.Success();
                }
                if (!await access.UserHasAsync(command.AssigneeId, ContentPermissions.Review, post.Scopes, ct))
                    return Result.Conflict(Texts.T("'{0}' does not hold the review right for this post now (is their shift running?).", command.AssigneeId));
                post.Assign(actor, command.AssigneeId, now,
                    await shifts.OfReviewAsync(command.AssigneeId, post.Scopes, post.AcceptedShiftId, ct), byRun: true);
                return Result.Success();
            }

            case WorkflowCommandTypes.FileInUnit:
            {
                string? path = null;
                if (command.UnitId is { } unitId)
                {
                    var unit = await units.ForPostAsync(post, unitId, ct);
                    if (!unit.IsSuccess) return unit.AsResult();
                    path = unit.Value.Path;
                }
                var previous = post.UnitId;
                if (post.ChangeUnit(access.Me, command.UnitId, path, now)) events.UnitChanged(post, previous);
                return Result.Success();
            }

            case WorkflowCommandTypes.Schedule:
            {
                var publisher = await DeciderPublishesAsync(post, actor, ct);
                if (!publisher.IsSuccess) return publisher;
                var kind = await kinds.ForPublishingAsync(post, ct);
                if (!kind.IsSuccess) return kind.AsResult();
                if (post.State != PostState.Published)
                {
                    var valid = await validation.CheckPostAsync(post, "schedule", ct);
                    if (!valid.IsSuccess) return valid;
                }
                var checks = await gate.CheckAsync(post, actor, command.OverrideReason, ct);
                if (!checks.IsSuccess) return checks;
                var plan = await desk.PlanAsync(post, ct, actor);
                post.Schedule(actor, command.PublishAt!.Value.ToUniversalTime(), now, plan.Pins, kind.Value.UrlPrefix, byRun: true,
                    urlPattern: kind.Value.UrlPattern);
                return Result.Success();
            }

            case WorkflowCommandTypes.Publish:
                return await PublishAsync(post, command, ct);

            case WorkflowCommandTypes.Unschedule:
            {
                var allowed = await DeciderAsync(actor, ContentPermissions.Publish, post.Scopes, "unschedule in this category now", ct);
                if (!allowed.IsSuccess) return allowed;
                post.Unschedule(actor, now);
                return Result.Success();
            }

            case WorkflowCommandTypes.Unpublish:
            {
                var allowed = await DeciderAsync(actor, ContentPermissions.Publish, post.Scopes, "unpublish in this category now", ct);
                if (!allowed.IsSuccess) return allowed;
                post.Unpublish(actor, command.Reason ?? PostRemovalReasons.Unpublished, command.Note, now);
                return Result.Success();
            }

            case WorkflowCommandTypes.ReleaseLocks:
                foreach (var locked in await store.LockedByRunAsync(command.RunId, ct))
                    locked.ReleaseLock(access.Me, "released by the workflow", now);
                return Result.Success();

            default:
                return Result.Invalid(new ValidationError(Texts.T("Unknown command '{0}'.", command.Type)));
        }
    }

    /// <summary>
    /// A run's <c>assign</c> is no looser than the manual steps. A person's decision needs their right to assign, and to
    /// replace or remove the reviewer of a post in review also their right to hand work over, as the manual transfer does.
    /// Without a decision the workflow takes nothing from anyone: no review from its reviewer, no post from an owner who may
    /// still edit it.
    /// </summary>
    private async Task<Result> MayAssignReviewerAsync(Post post, WorkflowDecision? decision, CancellationToken ct)
    {
        var inReview = post.State == PostState.InReview;
        if (decision is null)
        {
            if (inReview)
                return Result.Conflict(Texts.T("Without a person's decision the workflow does not replace or remove the reviewer of a post in review."));
            return post.OwnerMayEdit(access.Now, options.Value.OwnerEditWindow)
                ? Result.Conflict(Texts.T("Without a person's decision the workflow does not take a post from its owner while they may still edit it."))
                : Result.Success();
        }
        var assigner = await DeciderAsync(decision.UserId, ContentPermissions.Assign, post.Scopes, "assign reviewers here", ct);
        if (!assigner.IsSuccess || !inReview) return assigner;
        return await DeciderAsync(decision.UserId, ContentPermissions.Transfer, post.Scopes, "hand over work in this category now", ct);
    }

    /// <summary>
    /// Processing a post takes it from its owner, after which the workflow may give it to a reviewer without anyone's
    /// decision. So while the owner may still edit it (a draft, a returned post, or a submitted one within the edit
    /// window) the command carries out the owner's own decision. A decision on it is never anyone else's.
    /// </summary>
    private Result MayMarkProcessed(Post post, WorkflowDecision? decision)
    {
        if (decision is not null)
            return string.Equals(decision.UserId, post.OwnerId, StringComparison.Ordinal)
                ? Result.Success()
                : Result.Forbidden(Texts.T("Only the owner hands a Post in."));
        return post.OwnerMayEdit(access.Now, options.Value.OwnerEditWindow)
            ? Result.Conflict(Texts.T("Without the owner's decision the workflow does not take a post from its owner while they may still edit it."))
            : Result.Success();
    }

    /// <summary>The two commands about one content of the post.</summary>
    private async Task<Result> ApplyAsync(ContentItem content, WorkflowCommand command, CancellationToken ct)
    {
        var now = access.Now;
        if (command.Type == WorkflowCommandTypes.Assign)
        {
            if (command.Decision is { } decision)
            {
                var assigner = await DeciderAsync(decision.UserId, ContentPermissions.Assign, content.Scopes, "assign contents here", ct);
                if (!assigner.IsSuccess) return assigner;
            }
            content.AssignTask(command.Decision?.UserId ?? access.Me, command.AssigneeId, command.DueAt, now);
            return Result.Success();
        }

        string? path = null;
        if (command.UnitId is { } unitId)
        {
            var unit = await units.ForContentAsync(content, unitId, ct);
            if (!unit.IsSuccess) return unit.AsResult();
            path = unit.Value.Path;
        }
        content.ChangeUnit(access.Me, command.UnitId, path, now);
        content.SetDue(access.Me, command.DueAt, now);
        return Result.Success();
    }

    private async Task<Result> SetStateAsync(Post post, WorkflowCommand command, CancellationToken ct)
    {
        var now = access.Now;
        var decider = command.Decision!.UserId;
        switch (command.State)
        {
            case "submitted":
                if (!string.Equals(decider, post.OwnerId, StringComparison.Ordinal)) return Result.Forbidden(Texts.T("Only the owner submits a Post."));
                post.Submit(decider, now, byRun: true);
                return Result.Success();

            case "accepted":
            {
                var may = await DeciderAsync(decider, ContentPermissions.Accept, post.Scopes, "accept submissions in this category now", ct);
                if (!may.IsSuccess) return may;
                post.Accept(decider, null, now, byRun: true);
                return Result.Success();
            }

            case "approved":
            {
                var may = await DeciderAsync(decider, ContentPermissions.Review, post.Scopes, "review in this category now", ct);
                if (!may.IsSuccess) return may;
                if (post.State != PostState.InReview) return Result.Conflict(Texts.T("Cannot approve a Post that is {0}.", post.State));
                if (post.AssigneeId != decider) return Result.Forbidden(Texts.T("Only the assigned reviewer approves a Post in review."));
                var valid = await validation.CheckPostAsync(post, "approve", ct);
                if (!valid.IsSuccess) return valid;
                post.Approve(decider, now);
                var pipeline = await pipelines.CurrentAsync(ct);
                foreach (var content in (await contents.LoadAsync(post, ct)).Values)
                    if (content.OriginPostId == post.StablePublicId && !content.IsArchived
                        && ContentPipelines.StageOf(pipeline, content).Kind == StageKind.Work && pipeline.SubmitFrom(content.Stage) is { } submit)
                    {
                        content.Act(decider, submit, null, now);
                        content.ReleaseIfHandedIn(decider, pipeline, now);
                    }
                return Result.Success();
            }

            default: // returned
            {
                var may = await DeciderReturnsAsync(post, decider, ct);
                if (!may.IsSuccess) return may;
                post.Return(decider, command.Reason, now);
                return Result.Success();
            }
        }
    }

    private async Task<Result> PublishAsync(Post post, WorkflowCommand command, CancellationToken ct)
    {
        var now = access.Now;
        if (command.Decision is { } decision)
        {
            var publisher = await DeciderPublishesAsync(post, decision.UserId, ct);
            if (!publisher.IsSuccess) return publisher;
        }
        else if (!post.IsDue(now))
            return Result.Conflict(Texts.T("Without a person's decision the workflow only publishes a scheduled post whose time has come."));
        var kind = await kinds.ForPublishingAsync(post, ct);
        if (!kind.IsSuccess) return kind.AsResult();
        if (command.Decision is not { } by)
        {
            // The right was checked when it was scheduled: the revisions pinned then go live.
            var document = post.ContentLinks.Count == 0 ? null : await contents.PinnedDocumentAsync(post, ct);
            post.PublishIfDue(access.Me, now, document, kind.Value.UrlPrefix, kind.Value.UrlPattern);
            return Result.Success();
        }
        if (post.State != PostState.Published)
        {
            var valid = await validation.CheckPostAsync(post, "publish", ct);
            if (!valid.IsSuccess) return valid;
        }
        var checks = await gate.CheckAsync(post, by.UserId, command.OverrideReason, ct);
        if (!checks.IsSuccess) return checks;
        post.Publish(by.UserId, now, await desk.PlanAsync(post, ct, by.UserId), kind.Value.UrlPrefix, byRun: true,
            urlPattern: kind.Value.UrlPattern);
        return Result.Success();
    }

    private async Task<Result> DeciderAsync(string decider, string permission, IReadOnlyCollection<string> scopes, string what,
        CancellationToken ct) =>
        await access.UserHasAsync(decider, permission, scopes, ct)
            ? Result.Success()
            : Result.Forbidden(Texts.T("The person who decided may not {0} ({1}).", what, permission));

    /// <summary><see cref="PostAccess.RequirePublisherAsync"/> for the person who decided.</summary>
    private async Task<Result> DeciderPublishesAsync(Post post, string decider, CancellationToken ct)
    {
        var atDesk = await DeciderAsync(decider, ContentPermissions.Publish, post.Scopes, "publish in this category now", ct);
        if (!atDesk.IsSuccess) return atDesk;
        if ((post.OwnerId == decider || post.ReviewerId == decider)
            && !await access.UserHasAsync(decider, ContentPermissions.Editor, [.. post.CategoryKeys.Select(AccessScope.Category)], ct))
            return Result.Forbidden(Texts.T("The person who decided wrote or reviewed this Post: publishing it needs the standing editor right on its category."));
        return Result.Success();
    }

    /// <summary><see cref="AssignmentRights.RequireReturnAsync"/> for the person who decided.</summary>
    private async Task<Result> DeciderReturnsAsync(Post post, string decider, CancellationToken ct)
    {
        Task<bool> Has(string permission) => access.UserHasAsync(decider, permission, post.Scopes, ct);
        if (rights.WorkflowOwns && post.IsWorkflowManaged && post.AssigneeId == decider && await Has(ContentPermissions.Review))
            return Result.Success();
        if (await Has(ContentPermissions.Return) || (rights.WorkflowOwns && await Has(ContentPermissions.UnitAssign)))
            return Result.Success();
        return Result.Forbidden(Texts.T("The person who decided may not send this post back ({0}).", ContentPermissions.Return));
    }

    private async Task<WorkflowCommandResult> ResultAsync(Post post, Guid? contentId, bool replayed, CancellationToken ct)
    {
        var content = contentId is { } id ? (await store.ContentsAsync([id], ct)).FirstOrDefault() : null;
        return new WorkflowCommandResult(post.Id, post.Version, post.State, contentId, content?.Version, content?.Stage, replayed);
    }
}
