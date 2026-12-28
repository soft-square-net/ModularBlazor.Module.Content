using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using soft.square.net.WebApi.Modules.Content.Infrastructure;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.FeedAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Withdrawals;
using soft.square.net.WebApi.Modules.Content.Core.WithdrawalAggregate;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Modules.Content.UseCases.Live;
using soft.square.net.WebApi.SharedKernel;

namespace soft.square.net.WebApi.Modules.Content.Web.Configurations;

public static partial class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, data access, the
    /// services the use cases share, and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<ContentOptions>(settings.GetSection("Content"));
        services.AddInfrastructureServices();

        // Shared by the Post use cases.
        services.AddScoped<PostAccess>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Clock.DuePublishing>(); // the clock's work
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Clock.ReviewHandover>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Clock.LockExpiry>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Workflow.WorkflowSwitch>(); // the tenant's, read once
        services.AddScoped<ContentLockViews>();
        services.AddScoped<AssignmentRights>(); // the manual desk flow, or the workflow only (Content:Newsroom)
        services.AddScoped<ReviewShifts>(); // which shift gives a reviewer the review (the platform's grants)
        services.AddScoped<PostDetails>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Comments.PostCommentRules>();
        services.AddScoped<PostChanges>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate.PostTranslators>();
        services.AddScoped<PostEditors>();
        services.AddScoped<DeskPublishing>();
        services.AddScoped<PostContentEditing>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds.PostKindRules>();
        // Units (Organization) and the integration events the post use cases publish.
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Units.UnitRules>();
        services.AddScoped<ContentEventPublisher>();

        // Shared contents, the pipeline and the change feed.
        services.AddScoped<ContentPipelines>();
        services.AddScoped<ContentAccess>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.RichText.RichTextRights>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.RichText.RichTextGuard>();
        services.AddScoped<ContentAssignmentRights>();
        services.AddScoped<ContentDetails>();
        services.AddScoped<ContentChanges>();
        services.AddScoped<PostContents>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Revisions.RevisionFields>();
        services.AddScoped<PostDocumentSplit>();
        services.AddScoped<FeedReader>();
        services.AddScoped<IDomainEventHandler<FeedEvent>, FeedWriter>(); // first: the outbox row, then the effects
        services.AddScoped<IDomainEventHandler<FeedEvent>, FeedEventsToOutbox>(); // the same row as an integration event
        services.AddScoped<IDomainEventHandler<FeedEvent>, RecomposePostsOnContentChange>();
        services.AddScoped<IDomainEventHandler<ContentWorkItemChanged>, WorkItemsToOutbox>(); // content.work-item-*.v1
        services.AddScoped<IDomainEventHandler<ContentWorkItemRemoved>, WorkItemRemovalsToOutbox>(); // ... and the removal
        services.AddScoped<IDomainEventHandler<PostReviewChanged>, PostReviewsToOutbox>(); // content:post-review:{id}
        services.AddScoped<IDomainEventHandler<PostCorrectionChanged>, PostCorrectionsToOutbox>(); // content:decision:correction-{id}
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, LiveVersionToOutbox>(); // content.post-published/updated/unpublished
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists.PostListingWriter>(); // the public lists
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, soft.square.net.WebApi.Modules.Content.UseCases.Contents.PostAssetHolds>(); // Storage's holds of the live files (MD2)
        // MD3: the work item of a withdrawn file, and the old holds once its correction is committed.
        services.AddScoped<IDomainEventHandler<AssetWithdrawalChanged>, AssetWithdrawalsToOutbox>();
        services.AddScoped<IDomainEventHandler<PostLiveChanged>, WithdrawalFollower>();
        services.AddScoped<IFeedCommitObserver, AssetHoldsAfterWithdrawal>();
        services.AddScoped<WithdrawalViews>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists.ListingConcepts>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Lists.ListingAuthors>();
        services.AddScoped<ContentValidation>(); // DynamicFields' checks before review, acceptance and publication
        services.AddScoped<PublishGate>(); // the publish checks (IPublishChecks, the host's) before publish and schedule
        // The post render through DynamicFields' displays (the shared library's DisplayPageRenderer), and its page cache.
        soft.square.net.DynamicFields.Rendering.RenderingServices.AddDynamicFieldsRendering(services);
        services.AddSingleton<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.PostRenderCache>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.PostRendering>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Render.ChildPages>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.PublicPostLinking>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.PublicBylines>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.PublicCorrections>();
        services.AddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetPublished.PublishedFieldRules>();
        services.TryAddScoped<soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate.ReleasePostTranslationHandler>(); // translate asks it after holding a live language

        // Live: a nudge on content:post:{id} once feed rows are committed, and the post's scopes for the hub's check.
        services.AddScoped<IFeedCommitObserver, LivePostPublisher>();
        services.AddScoped<ILiveScopeResolver, PostLiveScopeResolver>();

        // Module.Seo's keyword links and related posts on every rendered page (SeoLinking.cs), when its package is referenced.
        AddSeoLinking(services);

        services.AddMediatorSourceGen();
        return services;
    }

    /// <summary>Implemented in SeoLinking.cs, which is compiled only with the Seo.Linking.Rendering package (SeoLinkingRenderingVersion).</summary>
    static partial void AddSeoLinking(IServiceCollection services);
}
