using Ardalis.Specification;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate;
using soft.square.net.WebApi.Modules.Content.UseCases.RichText;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Contracts.Publishing;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// The shared Post and content services over substituted platform contracts: posts through substituted repositories,
/// contents in an in-memory <see cref="FakeContentStore"/> (read through a repository that evaluates the specifications).
/// </summary>
public sealed class PostFixture
{
    public IAccessScopes Access { get; } = Substitute.For<IAccessScopes>();
    public IRepository<Post> Posts { get; } = Substitute.For<IRepository<Post>>();
    public IReadRepository<Post> Reader { get; } = Substitute.For<IReadRepository<Post>>();
    public IReadRepository<ContentItem> ContentReader { get; } = Substitute.For<IReadRepository<ContentItem>>();
    public FakeContentStore Store { get; } = new();
    public TestClock Clock { get; } = new();
    public IOptions<ContentOptions> Options { get; } = Microsoft.Extensions.Options.Options.Create(new ContentOptions());

    public FakePostKindCatalog KindCatalog { get; } = new();
    public FakeContentValidator Validator { get; } = new();
    public IIntegrationEvents Events { get; } = Substitute.For<IIntegrationEvents>();
    public ContentEventPublisher Publisher { get; }
    public ContentValidation Validation { get; }
    public PostKindRules Kinds { get; }

    public PostAccess PostAccess { get; }
    /// <summary>The tenant's switch, read afresh each time so that a test may turn it on (<c>Store.CommandsOn()</c>).</summary>
    public WorkflowSwitch Workflow => new(Store);
    public ContentLockViews Locks => new(PostAccess, Workflow);
    public PostDetails Details { get; }
    public PostChanges Changes { get; }
    public ContentPipelines Pipelines { get; }
    public ContentAccess ContentAccess { get; }
    public PostContents PostContents { get; }
    public PostEditors Editors { get; }
    public PostDocumentSplit Split { get; }
    public DeskPublishing Desk { get; }
    public PostContentEditing Editing { get; }
    public ContentDetails ContentDetails { get; }
    public IGrantStore Grants { get; } = Substitute.For<IGrantStore>();
    public ReviewShifts ReviewShifts { get; }
    public ContentChanges ContentChanges { get; }
    public RichTextRights RichText { get; private set; } = null!;
    public RichTextGuard Guard => new(KindCatalog);

    /// <summary>The host's publish checks, faked; none answers until a test adds one (<see cref="FakePublishChecks.Answers"/>).</summary>
    public FakePublishChecks Checks { get; } = new();
    /// <summary>False: the host has no <see cref="IPublishChecks"/> at all (a host before the contract).</summary>
    public bool ChecksInstalled { get; set; } = true;
    public IServiceProvider Services { get; } = Substitute.For<IServiceProvider>();
    public PublishGate Gate => new(Services, PostAccess, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

    /// <summary>The details as a tenant's host reads them (its default language).</summary>
    public PostDetails DetailsOf(ITenantContext? tenant) => new(Reader, ContentReader, PostAccess, Options, Kinds,
        new AssignmentRights(PostAccess, Options), Editors, new PostTranslators(PostAccess, Options), Workflow, Locks, RichText, tenant);

    public PostFixture(string userId)
    {
        Access.UserId.Returns(userId);
        Services.GetService(typeof(IPublishChecks)).Returns(_ => ChecksInstalled ? Checks : null);
        PostAccess = new PostAccess(Access, Clock);
        Kinds = new PostKindRules(KindCatalog, Store, Clock, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, Services);
        Editors = new PostEditors(PostAccess, Options);
        // Reads the settings when it is asked, so a test may switch the workflow's ownership on.
        Pipelines = new ContentPipelines(Store);
        RichText = new RichTextRights(PostAccess, Pipelines, Options);
        Details = DetailsOf(null);
        Changes = new PostChanges(Posts, Details);
        ReviewShifts = new ReviewShifts(Grants, Clock);
        ContentAccess = new ContentAccess(PostAccess);
        PostContents = new PostContents(Store);
        Split = new PostDocumentSplit(Store, PostContents, Pipelines);
        Desk = new DeskPublishing(PostContents, Pipelines, ContentAccess);
        Editing = new PostContentEditing(Store, PostContents, Editors, ContentAccess);
        ContentDetails = new ContentDetails(ContentReader, ContentAccess, Pipelines,
            AssignContentRights(new AssignmentRights(PostAccess, Options)), Locks, RichText);
        ContentChanges = new ContentChanges(Store, ContentAccess, ContentDetails);
        Publisher = new ContentEventPublisher(Events);
        Store.Publisher = Publisher;
        Validation = new ContentValidation(Validator, Store, Publisher, PostAccess,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        ContentReader.ListAsync(Arg.Any<ISpecification<ContentItem>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<ContentItem>>().Evaluate(Store.Contents).ToList());
        ContentReader.FirstOrDefaultAsync(Arg.Any<ISpecification<ContentItem>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<ISpecification<ContentItem>>().Evaluate(Store.Contents).FirstOrDefault());
    }

    /// <summary>Who may assign a content, under these assignment rules.</summary>
    public ContentAssignmentRights AssignContentRights(AssignmentRights rights) => new(ContentAccess, rights, Store);

    /// <summary>Every single-Post read (by id, and the detail read after a change) returns this Post.</summary>
    public void Stored(Post post)
    {
        Posts.FirstOrDefaultAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>()).Returns(post);
        Reader.FirstOrDefaultAsync(Arg.Any<ISpecification<Post>>(), Arg.Any<CancellationToken>()).Returns(post);
        Store.Posts.Add(post);
    }

    public void Allow(string permission) =>
        Access.HasPermissionAsync(permission, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(true);

    /// <summary>Acts as another user from now on.</summary>
    public void SignIn(string userId) => Access.UserId.Returns(userId);
}
