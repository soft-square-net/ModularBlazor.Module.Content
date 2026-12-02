using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Clock;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Clock;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Workflow;
using soft.square.net.WebApi.SharedKernel;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// The module's clock: tenant scopes, the lock and a real database around <see cref="DuePublishing"/> and
/// <see cref="ReviewHandover"/>.
/// </summary>
public sealed class ContentClockTicks : IDisposable
{
    private static readonly TenantInfo Acme = new("acme", "Acme", TenantStatus.Active, [], "", "acme");
    private static readonly TenantInfo Broken = new("broken", "Broken", TenantStatus.Active, [], "", "broken");
    private readonly ContentDatabase _database = new();
    private readonly FakeLock _lock = new();
    private readonly Warnings _log = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private ContentClock Clock(params string[] ready)
    {
        // The host's rights in a background scope: no signed-in user, and the reviewer's grants are gone.
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns((string?)null);

        var services = new ServiceCollection();
        services.AddScoped<ScopeTenant>();
        services.AddScoped<ITenantScopeInitializer>(sp => sp.GetRequiredService<ScopeTenant>());
        services.AddScoped(sp =>
        {
            var tenant = sp.GetRequiredService<ScopeTenant>().Id;
            if (tenant == Broken.Id) throw new InvalidOperationException("This tenant's database is down.");
            return _database.For(tenant);
        });
        services.AddScoped(sp =>
        {
            var context = sp.GetRequiredService<ContentDbContext>();
            return new DuePublishing(new EfRepository<Post>(context), new EfRepository<Post>(context),
                new PostAccess(access, TimeProvider.System), new PostContents(new ContentStore(context)),
                new WorkflowSwitch(new ContentStore(context)), new ContentStore(context));
        });
        services.AddScoped(sp =>
        {
            var context = sp.GetRequiredService<ContentDbContext>();
            return new LockExpiry(new ContentStore(context), new PostAccess(access, TimeProvider.System));
        });
        services.AddScoped(sp =>
        {
            var context = sp.GetRequiredService<ContentDbContext>();
            var options = Options.Create(new ContentOptions { Newsroom = new() { ReviewHandoverGrace = TimeSpan.Zero } });
            return new ReviewHandover(new EfRepository<Post>(context), new EfRepository<Post>(context),
                new PostAccess(access, TimeProvider.System), options, new WorkflowSwitch(new ContentStore(context)));
        });

        var directory = Substitute.For<ITenantDirectory>();
        directory.All.Returns([Broken, Acme]);
        var tenants = new ContentClockTenants();
        foreach (var id in ready) tenants.InitializeAsync(id == Acme.Id ? Acme : Broken, Ct).Wait(Ct);
        return new ContentClock(services.BuildServiceProvider(), directory, tenants, _lock,
            Options.Create(new ContentOptions()), _log);
    }

    private async Task<int> SeedInReviewAsync()
    {
        await using var context = _database.For("acme");
        var category = Category.Create("politics", "daily", "Politics");
        context.AddRange(Press.Create("daily", "Daily"), category);
        var now = DateTimeOffset.UtcNow;
        var post = Post.Create("owner-1", category, "A title", "A body", now);
        post.Submit("owner-1", now);
        post.Assign("manager-1", "reviewer-1", now);
        context.Add(post);
        await context.SaveChangesAsync(Ct);
        return post.Id;
    }

    /// <summary>Two due posts, one scheduled with its URL prefix and one without, and one with a prefix that is not due.</summary>
    private async Task<(int Due, int Legacy, int Later)> SeedScheduledAsync()
    {
        await using var context = _database.For("acme");
        var category = Category.Create("politics", "daily", "Politics");
        context.AddRange(Press.Create("daily", "Daily"), category);
        var then = DateTimeOffset.UtcNow.AddHours(-2);
        Post Scheduled(DateTimeOffset at, string? prefix)
        {
            var post = Post.Create("owner-1", category, "A title", "A body", then);
            post.Submit("owner-1", then);
            post.Assign("manager-1", "reviewer-1", then);
            post.Approve("reviewer-1", then);
            post.Schedule("desk-1", at, then, urlPrefix: prefix);
            context.Add(post);
            return post;
        }
        var legacy = Scheduled(then.AddHours(1), null);
        var due = Scheduled(then.AddHours(1), "news");
        var later = Scheduled(then.AddDays(1), "news");
        await context.SaveChangesAsync(Ct);
        return (due.Id, legacy.Id, later.Id);
    }

    [Fact]
    public async Task ATickPublishesDuePostsAndWarnsOnceOfThoseItCannot()
    {
        var (due, legacy, later) = await SeedScheduledAsync();
        var clock = Clock(Acme.Id);

        await clock.RunOnceAsync(Ct);
        await clock.RunOnceAsync(Ct);

        var published = await ReadAsync(due);
        published.State.ShouldBe(PostState.Published);
        published.PublishedUrlPrefix.ShouldBe("news");
        published.PublishedBy.ShouldBe("desk-1");
        published.History.Count(e => e.Action == "published (scheduled)").ShouldBe(1);
        (await ReadAsync(legacy)).State.ShouldBe(PostState.Scheduled);
        (await ReadAsync(later)).State.ShouldBe(PostState.Scheduled);
        var warning = _log.Messages.ShouldHaveSingleItem();
        warning.ShouldContain("will NOT be published automatically");
        warning.ShouldContain($": {legacy}. ");
    }

    [Fact]
    public async Task ATickAndPublishDueLeaveTheScheduleOfAKilledRunAlone()
    {
        var then = DateTimeOffset.UtcNow.AddHours(-2);
        int id;
        await using (var context = _database.For("acme"))
        {
            var category = Category.Create("politics", "daily", "Politics");
            context.AddRange(Press.Create("daily", "Daily"), category);
            var post = Post.Create("owner-1", category, "A title", "A body", then);
            var project = Guid.NewGuid();
            post.FollowWorkflowProject(project, ended: false);
            post.BindRun("elsa-workflows", "run-1", project, then);
            post.Schedule("desk-1", then.AddHours(1), then, urlPrefix: "news", byRun: true);
            post.NoteRunKilled(then);
            context.Add(post);
            await context.SaveChangesAsync(Ct);
            id = post.Id;
        }

        await Clock(Acme.Id).RunOnceAsync(Ct);

        var held = await ReadAsync(id);
        held.State.ShouldBe(PostState.Scheduled);
        held.ScheduledByRun.ShouldBeTrue();
        _log.Messages.ShouldBeEmpty();
        await using var check = _database.For("acme");
        var posts = new EfRepository<Post>(check);
        (await posts.ListAsync(new DueScheduledSpec(DateTimeOffset.UtcNow), Ct)).ShouldBeEmpty();
        (await posts.ListAsync(new DuePostIdsSpec(DateTimeOffset.UtcNow, withPrefix: true, 0, 10), Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ADuePostAnotherReplicaIsPublishingIsLeftToIt()
    {
        var (due, _, _) = await SeedScheduledAsync();
        _lock.Busy = true;

        await Clock(Acme.Id).RunOnceAsync(Ct);

        (await ReadAsync(due)).State.ShouldBe(PostState.Scheduled);
        _log.Messages.ShouldBeEmpty();
    }

    private async Task<Post> ReadAsync(int id)
    {
        await using var context = _database.For("acme");
        return (await new EfRepository<Post>(context).FirstOrDefaultAsync(new PostDetailSpec(id), Ct))!;
    }

    [Fact]
    public async Task ATickHandsTheReviewBackEvenWhenAnotherTenantFails()
    {
        var id = await SeedInReviewAsync();

        await Clock(Broken.Id, Acme.Id).RunOnceAsync(Ct);

        var post = await ReadAsync(id);
        post.State.ShouldBe(PostState.Accepted);
        post.AssigneeId.ShouldBeNull();
        post.History.ShouldContain(e => e.Action == "handed over" && e.Actor == ReviewHandover.ClockActor);
        _lock.Held.ShouldBe(0);
    }

    [Fact]
    public async Task ATenantAnotherReplicaHoldsIsLeftAlone()
    {
        var id = await SeedInReviewAsync();
        _lock.Busy = true;

        await Clock(Acme.Id).RunOnceAsync(Ct);

        (await ReadAsync(id)).State.ShouldBe(PostState.InReview);
    }

    [Fact]
    public async Task ATenantThatIsNotMigratedYetIsNotRead()
    {
        var id = await SeedInReviewAsync();

        await Clock().RunOnceAsync(Ct);

        (await ReadAsync(id)).State.ShouldBe(PostState.InReview);
        _lock.Asked.ShouldBe(0);
    }

    /// <summary>The clock's warnings (the broken tenant's aside).</summary>
    private sealed class Warnings : ILogger<ContentClock>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning && exception is null) Messages.Add(formatter(state, exception));
        }
    }

    private sealed class ScopeTenant : ITenantScopeInitializer
    {
        public string Id { get; private set; } = "";
        public void Use(TenantInfo tenant, string resolvedBy) => Id = tenant.Id;
    }

    private sealed class FakeLock : IContentClockLock
    {
        public bool Busy { get; set; }
        public int Asked { get; private set; }
        public int Held { get; private set; }

        public Task<IAsyncDisposable?> TryAcquireAsync(TenantInfo tenant, CancellationToken ct)
        {
            Asked++;
            if (Busy) return Task.FromResult<IAsyncDisposable?>(null);
            Held++;
            return Task.FromResult<IAsyncDisposable?>(new Release(this));
        }

        private sealed class Release(FakeLock owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                owner.Held--;
                return ValueTask.CompletedTask;
            }
        }
    }
}
