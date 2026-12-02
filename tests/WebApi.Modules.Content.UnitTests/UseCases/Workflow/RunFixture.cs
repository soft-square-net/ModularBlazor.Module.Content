using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Units;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;
using static soft.square.net.WebApi.Modules.Content.UnitTests.Core.ContentAggregate.ContentBuilder;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases.Workflow;

/// <summary>A post of a workflow run, the engine signed in with <c>content.unit.assign</c>, and the commands.</summary>
public sealed class RunFixture
{
    public const string Engine = "elsa-workflows";
    public const string Run = "run-1";
    public static readonly Guid Project = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");

    public PostFixture Posts { get; } = new(Engine);
    public FakeUnits Units { get; } = new();
    private int _commands;
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public RunFixture() => Posts.Allow(ContentPermissions.UnitAssign);

    public DateTimeOffset Now => Posts.Clock.Now;

    /// <summary>A stored draft that NewsRoom's events named as the draft of <see cref="Project"/>.</summary>
    public Post Draft(params ContentItem[] contents)
    {
        var post = contents.Length == 0
            ? PostBuilder.Draft(Now)
            : Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", Now,
                contents: [.. contents.Select(c => new ContentRef(c.Id))]);
        WithId(post, 7);
        post.FollowWorkflowProject(Project, ended: false);
        foreach (var content in contents) Posts.Store.Add(content);
        Posts.Stored(post);
        return post;
    }

    /// <summary>The draft bound to <see cref="Run"/>, with the tenant's workflow commands on.</summary>
    public Post Bound(params ContentItem[] contents)
    {
        var post = Draft(contents);
        post.BindRun(Engine, Run, Project, Now);
        Posts.Store.CommandsOn();
        return post;
    }

    /// <summary>A content made for no post, in the post's press and category.</summary>
    public static ContentItem Content(string text = "One") => Item(text);

    /// <summary>Gives this person the permission as a grant (what a workflow command checks for the person who decided).</summary>
    public void Grant(string user, params string[] permissions)
    {
        foreach (var permission in permissions)
            Posts.Access.UserHasPermissionAsync(user, permission, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
                .Returns(true);
    }

    public WorkflowCommand Command(Post post, string type, string? decider = null) =>
        new($"cmd-{++_commands}", Run, post.PressId, type, post.Version,
            Decision: decider is null ? null : new WorkflowDecision(decider, "task-1"));

    public RunWorkflowCommandHandler Handler()
    {
        var workflow = Posts.Workflow;
        return new RunWorkflowCommandHandler(Posts.Posts, Posts.Store, Posts.PostAccess, workflow, Posts.Options, Posts.Desk, Posts.Kinds,
            Posts.Validation, Posts.PostContents, Posts.Pipelines, new UnitRules(Units, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance),
            Posts.Publisher, Posts.ReviewShifts, new AssignmentRights(Posts.PostAccess, Posts.Options), Posts.Gate);
    }

    public async Task<Result<WorkflowCommandResult>> SendAsync(Post post, WorkflowCommand command) =>
        await Handler().Handle(new RunWorkflowCommand(post.Id, command), Ct);

    /// <summary>Sends it and expects success.</summary>
    public async Task<WorkflowCommandResult> DoAsync(Post post, WorkflowCommand command)
    {
        var result = await SendAsync(post, command);
        result.IsSuccess.ShouldBeTrue($"{command.Type}: {string.Join(" ", result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)))}");
        return result.Value;
    }
}

/// <summary>An in-memory unit directory.</summary>
public sealed class FakeUnits : IUnitLookup
{
    private readonly Dictionary<Guid, UnitInfo> _units = [];

    public void Add(UnitInfo unit) => _units[unit.Id] = unit;

    public Task<UnitInfo?> FindAsync(Guid unitId, CancellationToken ct) => Task.FromResult(_units.GetValueOrDefault(unitId));

    public void Forget(Guid unitId) { }
}
