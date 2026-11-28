using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>
/// What a content says its caller may do (<see cref="ContentDetail.Actions"/>, <see cref="ContentDetail.CanEdit"/>,
/// <see cref="ContentDetail.CanAssign"/>): the item page offers exactly that.
/// </summary>
public class ContentActions
{
    private const string Writer = "writer-1";
    private readonly PostFixture _fixture = new(Writer);
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private ContentItem Stored(string? assignee = Writer, string? origin = null)
    {
        var content = Item(origin: origin, creator: "someone");
        content.Assign("someone", null, assignee, _fixture.Clock.Now);
        _fixture.Store.Contents.Add(content);
        return content;
    }

    private async Task<ContentDetail> ReadAsync(ContentItem content)
    {
        var detail = await _fixture.ContentDetails.GetAsync(content.Id, Ct);
        detail.IsSuccess.ShouldBeTrue(string.Join(" ", detail.Errors));
        return detail.Value;
    }

    [Fact]
    public async Task TheWriterOfAnAssignedContentEditsAndSubmitsItAndNothingElse()
    {
        var detail = await ReadAsync(Stored());

        detail.Actions.ShouldBe(["start", "submit"]);
        detail.CanEdit.ShouldBeTrue();
        detail.CanAssign.ShouldBeFalse();
        detail.Title.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task TheDeskReviewsAcceptsAndReturnsASubmittedContent()
    {
        var content = Stored();
        content.Act(Writer, PipelineDefinition.Default.Action("submit"), null, _fixture.Clock.Now);
        _fixture.SignIn("desk");
        _fixture.Allow(ContentPermissions.Publish);

        var detail = await ReadAsync(content);

        detail.Actions.ShouldBe(["review", "accept", "return"]);
        detail.CanEdit.ShouldBeTrue();
        detail.CanAssign.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false, ContentPermissions.Assign, true)]
    [InlineData(true, ContentPermissions.Assign, true)] // a content of no workflow post is still assigned by hand
    [InlineData(true, ContentPermissions.UnitAssign, true)]
    [InlineData(false, ContentPermissions.UnitAssign, false)] // with the setting off the manual rule is the only one
    [InlineData(false, ContentPermissions.Publish, false)]
    public async Task AssigningIsOfferedByTheRuleTheAssignmentChecks(bool workflowOwns, string permission, bool expected)
    {
        var content = Stored();
        _fixture.Options.Value.Newsroom.WorkflowOwnsAssignment = workflowOwns;
        _fixture.SignIn("manager");
        _fixture.Allow(permission);
        _fixture.Allow(ContentPermissions.Review); // lets the caller see it

        (await ReadAsync(content)).CanAssign.ShouldBe(expected);
    }

    [Fact]
    public async Task OnAWorkflowsContentOnlyTheWorkflowIsOfferedTheAssignment()
    {
        var post = Content.Core.PostAggregate.Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A draft", "", _fixture.Clock.Now);
        post.FollowWorkflowProject(Guid.NewGuid(), ended: false);
        _fixture.Store.Posts.Add(post);
        var content = Stored(origin: post.PublicId);
        _fixture.Options.Value.Newsroom.WorkflowOwnsAssignment = true;

        _fixture.SignIn("manager");
        _fixture.Allow(ContentPermissions.Assign);
        (await ReadAsync(content)).CanAssign.ShouldBeFalse();

        _fixture.Allow(ContentPermissions.UnitAssign);
        (await ReadAsync(content)).CanAssign.ShouldBeTrue();
    }

    [Fact]
    public async Task AnArchivedContentOffersNothing()
    {
        var content = Stored();
        content.Archive("someone", _fixture.Clock.Now);
        _fixture.Allow(ContentPermissions.Assign);
        _fixture.Allow(ContentPermissions.Publish);

        var detail = await ReadAsync(content);

        detail.Actions.ShouldBeEmpty();
        detail.CanEdit.ShouldBeFalse();
        detail.CanAssign.ShouldBeFalse();
    }
}
