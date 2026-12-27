using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Calendar;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Publish;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Schedule;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;

/// <summary>The editorial calendar: which posts fall in a range, as what, and who gets to see which.</summary>
public class CalendarTests
{
    private readonly PostFixture _fixture = new(PostBuilder.Owner);
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private DateTimeOffset Now => _fixture.Clock.Now;

    private Post Approved(int id)
    {
        var post = WithId(Post.Create(PostBuilder.Owner, PostBuilder.Category(), "Post " + id, "", Now, PostKinds.News), id);
        post.Submit(PostBuilder.Owner, Now);
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Now);
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Now);
        post.Approve(PostBuilder.Reviewer, Now);
        _fixture.Stored(post);
        _fixture.SignIn(PostBuilder.Desk);
        _fixture.Allow(ContentPermissions.Publish);
        return post;
    }

    private async Task<Post> PublishedAsync(int id)
    {
        var post = Approved(id);
        (await new PublishPostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow,
            _fixture.Gate).Handle(new PublishPostCommand(post.Id, post.Version), Ct)).IsSuccess.ShouldBeTrue();
        return post;
    }

    private async Task<Post> ScheduledAsync(int id, DateTimeOffset at)
    {
        var post = Approved(id);
        (await new SchedulePostHandler(_fixture.Changes, _fixture.PostAccess, _fixture.Desk, _fixture.Kinds, _fixture.Validation, _fixture.Workflow,
            _fixture.Gate).Handle(new SchedulePostCommand(post.Id, post.Version, at), Ct)).IsSuccess.ShouldBeTrue();
        return post;
    }

    private static IReadOnlyList<CalendarRow> Rows(CalendarSpec spec, params Post[] posts) =>
        [.. spec.Evaluate(posts)];

    [Fact]
    public async Task APostPublishedInTheRangeIsInIt_OneOutsideIsNot()
    {
        var post = await PublishedAsync(1);
        var inside = new CalendarSpec(Now.AddDays(-1), Now.AddDays(1), _ => true);
        var outside = new CalendarSpec(Now.AddDays(1), Now.AddDays(5), _ => true);

        Rows(inside, post).Select(r => r.Id).ShouldBe([1]);
        Rows(outside, post).ShouldBeEmpty();
    }

    [Fact]
    public async Task AScheduledPostIsInTheRangeOfItsTime_AnApprovedOneIsNowhere()
    {
        var scheduled = await ScheduledAsync(2, Now.AddDays(3));
        var approved = Approved(3);
        var spec = new CalendarSpec(Now.AddDays(2), Now.AddDays(4), _ => true);

        Rows(spec, scheduled, approved).Select(r => r.Id).ShouldBe([2]);
        Rows(new CalendarSpec(Now.AddDays(4), Now.AddDays(6), _ => true), scheduled).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheHandlerMarksEachPostWithWhatItIsOrdersByTimeAndSkipsWhatIsOutside()
    {
        var published = await PublishedAsync(4);
        var scheduled = await ScheduledAsync(5, Now.AddDays(2));
        var from = Now.AddDays(-1);
        var to = Now.AddDays(10);
        var rows = new[]
        {
            new CalendarRow(5, "Later", "news", "c", PostState.Scheduled, null, scheduled.ScheduledFor),
            new CalendarRow(4, "Earlier", "news", "c", PostState.Published, published.PublishedAt, null),
            new CalendarRow(6, "Scheduled but not in range", "news", "c", PostState.Scheduled, null, Now.AddDays(30)),
            new CalendarRow(7, "No longer waiting", "news", "c", PostState.Approved, null, Now.AddDays(2)),
        };
        _fixture.Reader.ListAsync(Arg.Any<CalendarSpec>(), Arg.Any<CancellationToken>()).Returns(rows.ToList());

        var result = await new GetCalendarHandler(_fixture.Reader, _fixture.PostAccess).Handle(new GetCalendarQuery(from, to), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Select(e => (e.Id, e.Event)).ShouldBe([(4, CalendarEvents.Published), (5, CalendarEvents.Scheduled)]);
    }

    [Fact]
    public async Task APostPublishedAndStillCarryingATimeIsMarkedPublished()
    {
        var row = new CalendarRow(8, "Out", "news", "c", PostState.Published, Now, Now.AddHours(-2));
        _fixture.Reader.ListAsync(Arg.Any<CalendarSpec>(), Arg.Any<CancellationToken>()).Returns(new List<CalendarRow> { row });

        var result = await new GetCalendarHandler(_fixture.Reader, _fixture.PostAccess)
            .Handle(new GetCalendarQuery(Now.AddDays(-1), Now.AddDays(1)), Ct);

        result.Value.ShouldHaveSingleItem().Event.ShouldBe(CalendarEvents.Published);
    }

    [Fact]
    public async Task ARangeThatEndsBeforeItStartsIsRefused()
    {
        var result = await new GetCalendarHandler(_fixture.Reader, _fixture.PostAccess)
            .Handle(new GetCalendarQuery(Now, Now.AddDays(-1)), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
    }
}
