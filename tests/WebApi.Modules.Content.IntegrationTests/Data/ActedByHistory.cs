using System.Text.Json;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Data;

/// <summary>
/// History written while acting as someone (impersonation) names the real person too: "Mona (by Ahmed)". Written
/// in person, it names nobody else.
/// </summary>
public sealed class ActedByHistory : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
    private readonly ContentDatabase _database = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private async Task<Category> SeedCategoryAsync()
    {
        await using var context = _database.For("acme");
        var category = Category.Create("politics", "daily", "Politics");
        await new EfRepository<Press>(context).AddAsync(Press.Create("daily", "Daily"), Ct);
        await new EfRepository<Category>(context).AddAsync(category, Ct);
        return category;
    }

    private static PostNode Paragraph(string id, string text) =>
        new(id, PostKinds.Article, "block.paragraph", 1,
            JsonDocument.Parse($$"""{ "text": "{{text}}" }""").RootElement.Clone(), JsonDocument.Parse("{}").RootElement.Clone(), []);

    [Fact]
    public async Task EntriesWrittenWhileActingNameTheRealPerson()
    {
        var category = await SeedCategoryAsync();
        int postId;
        Guid contentId;
        await using (var context = _database.For("acme", access: new Acting(user: "mona", actor: "ahmed")))
        {
            var post = Post.Create("mona", category, "A title", "A body", Now);
            post.Submit("mona", Now);
            var content = ContentItem.Create("mona", "daily", "politics", Post.NewPublicId(), Paragraph("p1", "One"), "assigned", Now);
            context.Posts.Add(post);
            context.Contents.Add(content);
            await context.SaveChangesAsync(Ct);
            (postId, contentId) = (post.Id, content.Id);
        }

        await using var reader = _database.For("acme");
        var stored = await new EfRepository<Post>(reader).FirstOrDefaultAsync(new PostDetailSpec(postId), Ct);
        stored!.History.ShouldAllBe(e => e.Actor == "mona" && e.ActedBy == "ahmed");
        var item = await new EfRepository<ContentItem>(reader).FirstOrDefaultAsync(new ContentDetailSpec(contentId), Ct);
        item!.History.ShouldHaveSingleItem().ActedBy.ShouldBe("ahmed");
    }

    [Fact]
    public async Task EntriesWrittenInPersonNameNobodyElse()
    {
        var category = await SeedCategoryAsync();
        int postId;
        await using (var context = _database.For("acme", access: new Acting(user: "mona", actor: null)))
        {
            var post = Post.Create("mona", category, "A title", "A body", Now);
            context.Posts.Add(post);
            await context.SaveChangesAsync(Ct);
            postId = post.Id;
        }

        await using var reader = _database.For("acme");
        (await new EfRepository<Post>(reader).FirstOrDefaultAsync(new PostDetailSpec(postId), Ct))!
            .History.ShouldAllBe(e => e.ActedBy == null);
    }

    private sealed class Acting(string user, string? actor) : IAccessScopes
    {
        public string? UserId => user;
        public string? ActorId => actor;
        public Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasPermissionAsync(string permission, IReadOnlyCollection<string> resourceScopes, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> ScopesAsync(string permission, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyCollection<string>> PermissionsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task<bool> UserHasPermissionAsync(string userId, string permission, IReadOnlyCollection<string> resourceScopes, CancellationToken ct = default) => Task.FromResult(false);
    }
}
