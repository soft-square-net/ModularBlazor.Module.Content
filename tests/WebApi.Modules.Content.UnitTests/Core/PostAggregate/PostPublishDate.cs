using System.Text.Json;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Core.PostAggregate;

/// <summary>
/// The publish date Content filled in when a post was made becomes the real one when it is first published; a date the
/// writer chose stays, and a later publication keeps the first one's date.
/// </summary>
public class PostPublishDate
{
    private static readonly DateTimeOffset Created = new(2026, 12, 1, 9, 30, 42, TimeSpan.Zero);

    private static PostDocument Document(string? date) => new(PostKinds.Article, 1,
        JsonSerializer.SerializeToElement(date is null ? new Dictionary<string, string>() : new() { ["datePublished"] = date }),
        JsonSerializer.SerializeToElement(new { }), []);

    private static Post Approved(PostDocument document)
    {
        var post = Post.Create(PostBuilder.Owner, PostBuilder.Category(), "A title", "", Created, PostKinds.Article, document);
        post.Submit(PostBuilder.Owner, Created.AddHours(1));
        post.Accept(PostBuilder.Manager, PostBuilder.Shift, Created.AddHours(2));
        post.Assign(PostBuilder.Manager, PostBuilder.Reviewer, Created.AddHours(2));
        post.Approve(PostBuilder.Reviewer, Created.AddHours(3));
        return post;
    }

    private static string? PublishedDate(Post post) =>
        JsonDocument.Parse(post.PublishedDocumentJson!).RootElement.GetProperty("content").TryGetProperty("datePublished", out var date)
            ? date.GetString() : null;

    [Theory]
    [InlineData("2026-12-01T09:30:42Z", "2026-12-03T09:30:42Z")] // as Content wrote it
    [InlineData("2026-12-01T09:30:00Z", "2026-12-03T09:30:42Z")] // saved again by an editor that keeps minutes
    [InlineData("2026-12-01T11:30:42+02:00", "2026-12-03T11:30:42+02:00")] // at the server's or the writer's offset, which stays
    public void TheDateContentFilledInBecomesThePublicationsDate(string filledIn, string expected)
    {
        var post = Approved(Document(filledIn));

        post.Publish(PostBuilder.Reviewer, Created.AddDays(2));

        PublishedDate(post).ShouldBe(expected);
    }

    [Theory]
    [InlineData("2026-11-20T08:00:00Z")]
    [InlineData("2026-12-01T10:30:42Z")]
    public void ADateTheWriterChoseStays(string chosen)
    {
        var post = Approved(Document(chosen));

        post.Publish(PostBuilder.Reviewer, Created.AddDays(2));

        PublishedDate(post).ShouldBe(chosen);
    }

    [Fact]
    public void APostWithoutADateGetsNone()
    {
        var post = Approved(Document(null));

        post.Publish(PostBuilder.Reviewer, Created.AddDays(2));

        PublishedDate(post).ShouldBeNull();
    }

    [Fact]
    public void ALaterPublicationKeepsTheFirstOnesDate()
    {
        var document = Document("2026-12-01T09:30:42Z");

        document.WithPublishDate(Created, Created.AddDays(2)).RootText("datePublished").ShouldBe("2026-12-03T09:30:42Z");
        // The working document still holds the date Content filled in: each publication dates it by the first one.
        document.RootText("datePublished").ShouldBe("2026-12-01T09:30:42Z");
    }
}
