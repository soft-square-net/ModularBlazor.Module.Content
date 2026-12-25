using System.Globalization;
using soft.square.net.Content.Contracts;
using soft.square.net.WebApi.Contracts.Decisions;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Content.Core.AuthorAggregate;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Corrections;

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

    /// <summary>A public author record changed (<c>content.author-changed.v1</c>); one that is not public, and was not, is nobody's news.</summary>
    /// <param name="was">The address it was public at before; null when it was not public.</param>
    public void AuthorChanged(AuthorProfile author, string? was)
    {
        if (!author.Published && was is null) return;
        events.Publish(ContentEventTypes.AuthorChanged,
            new AuthorChanged(author.Slug, was == author.Slug ? null : was, author.Published), ContentEventTypes.AuthorSubject(author.Slug));
    }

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

    /// <summary>
    /// The platform's work-item events for a post's review (<c>content:post-review:{postId}</c>): assigned to the reviewer,
    /// then closed under the same reviewer when the post leaves review.
    /// </summary>
    public void PostReview(PostReviewChanged change)
    {
        var item = new WorkItemSnapshot(
            new WorkItemRef(ContentWorkItems.Module, ContentWorkItems.PostReview, change.PostId.ToString(CultureInfo.InvariantCulture)),
            change.Title, ReviewStateOf(change.State), AssigneeOf(change.AssigneeId), null,
            change.UnitId is { } unit ? UnitPathRules.Id(unit) : null);
        if (change.Assigned) events.PublishWorkItemAssigned(item, AssigneeOf(change.PreviousAssigneeId), change.UnitPath);
        else events.PublishWorkItemStateChanged(item, ReviewStateOf(change.PreviousState), change.UnitPath);
    }

    /// <summary>
    /// A correction asked for as a decision task (<c>content:decision:correction-{postId}</c>) of whoever may publish the
    /// post; "My work" tells them. It closes when it is answered, or when the post is published again or taken down.
    /// </summary>
    public void PostCorrection(PostCorrectionChanged change)
    {
        var titles = CorrectionDecision.Titles(change.Title);
        var item = new WorkItemSnapshot(
            new WorkItemRef(ContentWorkItems.Module, DecisionTasks.WorkItemType, CorrectionDecision.IdOf(change.PostId)), titles["en"],
            change.Status switch
            {
                PostCorrectionStatus.Asked => DecisionTasks.OpenState,
                PostCorrectionStatus.Answered => DecisionTasks.AnsweredState,
                _ => DecisionTasks.CancelledState
            },
            WorkItemAssignee.Approvers(ContentPermissions.Publish), null, change.UnitId is { } unit ? UnitPathRules.Id(unit) : null)
        {
            Titles = titles,
            Approvers = CorrectionDecision.Approvers(change.Scopes, change.OwnerId)
        };
        if (change.Status == PostCorrectionStatus.Asked) events.PublishWorkItemAssigned(item, null, change.UnitPath);
        else events.PublishWorkItemStateChanged(item, DecisionTasks.OpenState, change.UnitPath);
    }

    /// <summary>A post's state as its review's work-item state: open only while in review.</summary>
    public static string ReviewStateOf(PostState state) => state switch
    {
        PostState.InReview => ContentWorkItems.PostReviewStates.InReview,
        PostState.Returned => ContentWorkItems.PostReviewStates.Returned,
        // Back to the queue: handed over at a shift's end, or by hand.
        PostState.Accepted => ContentWorkItems.PostReviewStates.HandedBack,
        _ => ContentWorkItems.PostReviewStates.Done
    };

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

/// <summary>
/// The work item <c>content:content:{id}</c> as the manifest declares it. The states are the built-in pipeline's stages,
/// named as the client names them (<c>ContentNames.Stage</c> and its <c>i18n/ar.json</c>); a tenant's own pipeline with
/// other keys has no names and no closed state here.
/// </summary>
public static class LibraryContentWorkItems
{
    private static Dictionary<string, string> Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    public static WorkItemTypeDefinition Definition { get; } = new(ContentWorkItems.Content)
    {
        PagePattern = "contents/items/{id}",
        ClosedStates = [ContentWorkItems.States.Accepted],
        Titles = Text("Content item", "عنصر محتوى"),
        StateTitles = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [ContentWorkItems.States.Assigned] = Text("Assigned", "مكلَّف به"),
            [ContentWorkItems.States.InProgress] = Text("In progress", "قيد العمل"),
            [ContentWorkItems.States.Submitted] = Text("Submitted", "مُرسل"),
            [ContentWorkItems.States.InReview] = Text("In review", "قيد المراجعة"),
            [ContentWorkItems.States.Accepted] = Text("Accepted", "مقبول"),
            [ContentWorkItems.States.Returned] = Text("Returned", "مُعاد")
        }
    };
}

/// <summary>The work item <c>content:post-review:{postId}</c> as the manifest declares it.</summary>
public static class PostReviewWorkItems
{
    private static Dictionary<string, string> Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    public static WorkItemTypeDefinition Definition { get; } = new(ContentWorkItems.PostReview)
    {
        PagePattern = "contents/posts/{id}",
        ClosedStates = ContentWorkItems.PostReviewStates.Closed,
        Titles = Text("Post review", "مراجعة منشور"),
        StateTitles = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [ContentWorkItems.PostReviewStates.InReview] = Text("To review", "بانتظار المراجعة"),
            [ContentWorkItems.PostReviewStates.Done] = Text("Reviewed", "رُوجع"),
            [ContentWorkItems.PostReviewStates.Returned] = Text("Returned to the author", "أُعيد إلى الكاتب"),
            [ContentWorkItems.PostReviewStates.HandedBack] = Text("Handed back to the queue", "أُعيد إلى قائمة الانتظار")
        }
    };
}

/// <summary>The decision tasks of this module (the corrections asked for) as the manifest declares them.</summary>
public static class CorrectionWorkItems
{
    private static Dictionary<string, string> Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    public static WorkItemTypeDefinition Definition { get; } = new(DecisionTasks.WorkItemType)
    {
        PagePattern = DecisionTasks.PagePattern(ContentWorkItems.Module),
        ClosedStates = [DecisionTasks.AnsweredState, DecisionTasks.CancelledState],
        Titles = Text("Correction request", "طلب تصحيح"),
        StateTitles = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            [DecisionTasks.OpenState] = Text("Waiting for an answer", "بانتظار الإجابة"),
            [DecisionTasks.AnsweredState] = Text("Answered", "أُجيب"),
            [DecisionTasks.CancelledState] = Text("Closed", "أُغلق")
        }
    };
}

/// <summary>A correction asked for, or no longer open, as the platform's work-item events, in the same save.</summary>
public sealed class PostCorrectionsToOutbox(ContentEventPublisher publisher) : IDomainEventHandler<PostCorrectionChanged>
{
    public Task HandleAsync(PostCorrectionChanged domainEvent, CancellationToken cancellationToken)
    {
        publisher.PostCorrection(domainEvent);
        return Task.CompletedTask;
    }
}

/// <summary>A post's review as the platform's work-item events, in the same save.</summary>
public sealed class PostReviewsToOutbox(ContentEventPublisher publisher) : IDomainEventHandler<PostReviewChanged>
{
    public Task HandleAsync(PostReviewChanged domainEvent, CancellationToken cancellationToken)
    {
        publisher.PostReview(domainEvent);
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
