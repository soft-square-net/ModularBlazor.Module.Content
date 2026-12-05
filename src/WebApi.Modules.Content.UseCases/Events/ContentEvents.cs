using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Events;

/// <summary>
/// Adds Content's integration events (<see cref="ContentEventTypes"/>, records in <c>Content.Contracts</c>) to the outbox of
/// the save that makes the change; the platform sends them once it commits.
/// </summary>
public sealed class ContentEventPublisher(IIntegrationEvents events)
{
    public void PostCreated(Post post) =>
        events.Publish(ContentEventTypes.PostCreated,
            new PostCreated(post.Id, post.StablePublicId, post.Version, post.PostKind, post.Title, post.OwnerId, post.State.ToString(),
                post.PressId, post.PrimaryCategoryId, post.Categories, [.. post.Contents.Select(c => c.ContentId)], post.UnitId, post.UnitPath,
                post.CreatedAt, post.TermIds),
            ContentEventTypes.PostSubject(post.Id), post.UnitPath);

    public void CategoriesChanged(Post post, IReadOnlyList<string> previous) =>
        events.Publish(ContentEventTypes.PostCategoriesChanged,
            new PostCategoriesChanged(post.Id, post.StablePublicId, post.Version, post.PressId, post.PrimaryCategoryId, post.Categories, previous,
                post.UnitId, post.UnitPath, post.TermIds),
            ContentEventTypes.PostSubject(post.Id), post.UnitPath);

    public void UnitChanged(Post post, Guid? previous) =>
        events.Publish(ContentEventTypes.PostUnitChanged,
            new PostUnitChanged(post.Id, post.StablePublicId, post.Version, post.PressId, post.PrimaryCategoryId, post.Categories,
                post.UnitId, post.UnitPath, previous, post.TermIds),
            ContentEventTypes.PostSubject(post.Id), post.UnitPath);

    /// <summary>A feed row, mapped one to one (<see cref="ContentEventTypes.OfFeedType"/>); a type without a mapping is skipped.</summary>
    public void Feed(FeedEvent e)
    {
        if (!ContentEventTypes.OfFeedType.TryGetValue(e.Type, out var type)) return;
        var detail = e.Detail is { Length: > FeedEntry.DetailLength } text ? text[..FeedEntry.DetailLength] : e.Detail;
        events.Publish(type, new ContentFeedEvent(e.Type, e.PostId, e.ContentId, e.Version, e.Revision, e.Stage, e.PostState, e.By, e.At, detail),
            SubjectOf(e.PostId, e.ContentId), e.UnitPath);
    }

    /// <summary>A change of what readers get: <c>content.post-published/updated/unpublished.v1</c>.</summary>
    /// <param name="rows">Every post's address rows with the slugs of this post's, this post's own as they are being saved.</param>
    public void LiveVersion(PostLiveChanged change, IReadOnlyList<PostAddress> rows, IReadOnlyList<string> writers)
    {
        var post = change.Post;
        var publicPath = PostDetails.Permalink(post.StablePublicId);
        // The addresses this post answers for: its own, unless another post holds them (PostAddress.Holder).
        var held = post.Addresses
            .Where(a => PostAddress.Holder(rows.Where(r => r.PostId != post.Id && r.Prefix == a.Prefix && r.Slug == a.Slug).Append(a), [])?.PostId
                == a.PostId)
            .ToList();
        var subject = ContentEventTypes.PostSubject(post.Id);

        if (change.Change == PostLiveChange.Removed)
        {
            events.Publish(ContentEventTypes.PostUnpublished,
                new PostUnpublished(post.Id, post.StablePublicId, change.Version, change.Reason!, post.PostKind, post.PressId,
                    post.PrimaryCategoryId, post.Categories, post.UnitId, post.UnitPath, publicPath, change.Permalink, Refs(held),
                    change.Languages ?? [], post.OwnerId, writers, change.At, change.By),
                subject, post.UnitPath);
            return;
        }

        var (type, what) = change.Change switch
        {
            PostLiveChange.Published => (ContentEventTypes.PostPublished, PostPublicationChanges.Published),
            PostLiveChange.Republished => (ContentEventTypes.PostUpdated, PostPublicationChanges.Republished),
            PostLiveChange.Translations => (ContentEventTypes.PostUpdated, PostPublicationChanges.Translations),
            PostLiveChange.AssetWithdrawn => (ContentEventTypes.PostUpdated, PostPublicationChanges.AssetWithdrawn),
            _ => (ContentEventTypes.PostUpdated, PostPublicationChanges.Filing)
        };
        var live = Refs(post.Addresses.Where(a => a.IsLive));
        events.Publish(type,
            new PostPublication(post.Id, post.StablePublicId, change.Version, what, post.PostKind, post.PublishedTitle ?? post.Title,
                post.PressId, post.PrimaryCategoryId, post.Categories, post.UnitId, post.UnitPath, publicPath, post.CanonicalPath(),
                post.PublishedUrlPrefix, live,
                Refs(held.Where(a => !a.IsLive && live.All(l => l.Path != a.Path))),
                post.PublishedTranslations.Select(t => t.Language).ToList(), post.OwnerId, writers,
                post.PublishedAt ?? change.At, post.PublishedUpdatedAt ?? change.At, change.By),
            subject, post.UnitPath);
    }

    private static IReadOnlyList<PostAddressRef> Refs(IEnumerable<PostAddress> addresses) =>
        addresses.OrderBy(a => a.Path, StringComparer.Ordinal).ThenBy(a => a.Culture, StringComparer.Ordinal)
            .Select(a => new PostAddressRef(a.Culture == PostAddress.NoCulture ? null : a.Culture, a.Path)).ToList();

    public void ValidationFailed(ContentValidationFailed failure, string? unitPath) =>
        events.Publish(ContentEventTypes.ValidationFailed, failure, SubjectOf(failure.PostId, failure.ContentId), unitPath);

    /// <summary>The platform's work-item events for a content (<c>content:content:{id}</c>, state = its stage key).</summary>
    public void WorkItem(ContentWorkItemChanged change)
    {
        var unitPath = change.UnitPath;
        var item = new WorkItemSnapshot(new WorkItemRef(ContentWorkItems.Module, ContentWorkItems.Content, change.ContentId.ToString("D")),
            change.Title, change.Stage, AssigneeOf(change.AssigneeId), change.DueAt,
            change.UnitId is { } unit ? UnitPathRules.Id(unit) : null);
        if (change.Change == ContentWorkItemChange.Assigned) events.PublishWorkItemAssigned(item, AssigneeOf(change.PreviousAssigneeId), unitPath);
        else events.PublishWorkItemStateChanged(item, change.PreviousStage, unitPath);
    }

    /// <summary>The content was archived or deleted: lists of work items (the platform's "My work") drop it.</summary>
    public void WorkItemRemoved(ContentWorkItemRemoved removed) =>
        events.PublishWorkItemRemoved(
            new WorkItemRemoved(new WorkItemRef(ContentWorkItems.Module, ContentWorkItems.Content, removed.ContentId.ToString("D")))
            {
                Reason = removed.Reason
            },
            removed.UnitPath);

    /// <summary>The platform's work-item events for a withdrawn file (<c>content:asset-withdrawn:{id}</c>).</summary>
    public void AssetWithdrawal(AssetWithdrawalChanged change)
    {
        var w = change.Withdrawal;
        var item = new WorkItemSnapshot(new WorkItemRef(ContentWorkItems.Module, ContentWorkItems.AssetWithdrawn, w.Id.ToString("D")),
            w.Title, w.State, AssigneeOf(w.OwnerId), null, w.UnitId is { } unit ? UnitPathRules.Id(unit) : null);
        if (change.Assigned) events.PublishWorkItemAssigned(item, null, w.UnitPath);
        else events.PublishWorkItemStateChanged(item, change.PreviousState, w.UnitPath);
    }

    private static WorkItemAssignee? AssigneeOf(string? userId) => userId is null ? null : WorkItemAssignee.User(userId);

    private static string SubjectOf(int? postId, Guid? contentId) =>
        postId is { } post ? ContentEventTypes.PostSubject(post) : contentId is { } content ? ContentEventTypes.ContentSubject(content) : "content";
}

/// <summary>
/// Maps every feed row onto the integration outbox in the save that raised it (registered after <c>FeedWriter</c>): the
/// feed (<c>GET /events</c>) and the integration events never disagree.
/// </summary>
public sealed class FeedEventsToOutbox(ContentEventPublisher publisher) : IDomainEventHandler<FeedEvent>
{
    public Task HandleAsync(FeedEvent domainEvent, CancellationToken cancellationToken)
    {
        publisher.Feed(domainEvent);
        return Task.CompletedTask;
    }
}

/// <summary>A change of a post's live version as its integration event, in the same save.</summary>
public sealed class LiveVersionToOutbox(ContentEventPublisher publisher, IContentStore store) : IDomainEventHandler<PostLiveChanged>
{
    public async Task HandleAsync(PostLiveChanged domainEvent, CancellationToken cancellationToken)
    {
        var slugs = domainEvent.Post.Addresses.Select(a => a.Slug).Distinct(StringComparer.Ordinal).ToList();
        var rows = await store.AddressesWithSlugsAsync(slugs, cancellationToken);
        var writers = await store.WritersAsync(domainEvent.Pins ?? domainEvent.Post.PublishedPins, cancellationToken);
        publisher.LiveVersion(domainEvent, rows, writers);
    }
}

/// <summary>An archived or deleted content as the platform's work-item removal, in the same save.</summary>
public sealed class WorkItemRemovalsToOutbox(ContentEventPublisher publisher) : IDomainEventHandler<ContentWorkItemRemoved>
{
    public Task HandleAsync(ContentWorkItemRemoved domainEvent, CancellationToken cancellationToken)
    {
        publisher.WorkItemRemoved(domainEvent);
        return Task.CompletedTask;
    }
}

/// <summary>A content's stage move or assignment as the platform's work-item events, in the same save.</summary>
public sealed class WorkItemsToOutbox(ContentEventPublisher publisher) : IDomainEventHandler<ContentWorkItemChanged>
{
    public Task HandleAsync(ContentWorkItemChanged domainEvent, CancellationToken cancellationToken)
    {
        publisher.WorkItem(domainEvent);
        return Task.CompletedTask;
    }
}

/// <summary>A withdrawn file's work item as the platform's events, in the same save.</summary>
public sealed class AssetWithdrawalsToOutbox(ContentEventPublisher publisher) : IDomainEventHandler<AssetWithdrawalChanged>
{
    public Task HandleAsync(AssetWithdrawalChanged domainEvent, CancellationToken cancellationToken)
    {
        publisher.AssetWithdrawal(domainEvent);
        return Task.CompletedTask;
    }
}
