using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.PublishDue;

/// <summary>
/// Publishes the due scheduled posts, each with its contents at the revisions pinned when it was scheduled, under its kind's
/// URL prefix. A post whose kind has lost its published root field, or while DynamicFields cannot answer, stays scheduled
/// and is published by a later run. Nothing needs to call this: the module's clock publishes due posts
/// (<c>Clock.DuePublishing</c>). It remains for posts the clock can't publish.
/// </summary>
public sealed class PublishDuePostsHandler(IRepository<Post> posts, PostAccess access, PostContents contents, PostKindRules kinds,
    WorkflowSwitch workflow, PublishGate? gate = null)
    : ICommandHandler<PublishDuePostsCommand, Result<IReadOnlyList<int>>>
{
    public async ValueTask<Result<IReadOnlyList<int>>> Handle(PublishDuePostsCommand command, CancellationToken ct)
    {
        var allowed = await access.RequireTenantWideAsync(ContentPermissions.Publish,
            Texts.T("Publishing due posts needs the publish right for the whole tenant."), ct);
        if (!allowed.IsSuccess) return allowed.As<IReadOnlyList<int>>();

        var published = new List<int>();
        foreach (var post in await posts.ListAsync(new DueScheduledSpec(access.Now), ct))
        {
            if (!post.IsDue(access.Now) || await workflow.OwnsAsync(post, ct)) continue; // a run publishes its own posts
            var kind = await kinds.ForPublishingAsync(post, ct);
            if (!kind.IsSuccess) continue; // logged by the rules when DynamicFields is down; retried by the next run
            if (gate is not null && await gate.BlockedAtDueTimeAsync(post, ct) is { } held)
            {
                if (post.NoteHeldByChecks(ReviewHandover.ClockActor, access.Now, held)) await posts.UpdateAsync(post, ct);
                continue; // the checks block it now: it stays scheduled
            }
            var document = await contents.DueDocumentAsync(post, ct);
            if (!post.PublishIfDue(access.Me, access.Now, document, kind.Value.UrlPrefix, kind.Value.UrlPattern)) continue;
            await posts.UpdateAsync(post, ct);
            published.Add(post.Id);
        }
        return published;
    }
}
