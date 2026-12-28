using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.Module.Content.Pages;
using soft.square.net.ModularBlazor.Abstractions.Menus;
using soft.square.net.Share.All;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// My desk: the user's posts and tasks grouped by what they have to do, who has a sent post, and a new post from a title, a
/// category and a kind, opened to be written.
/// </summary>
public sealed class DeskPageTests : ContentPageHost
{
    private readonly IMenuService _menus = Substitute.For<IMenuService>();

    public DeskPageTests()
    {
        _menus.Zone(Arg.Any<string>()).Returns([]);
        Services.AddSingleton(_menus);
        Posts();
        Work();
        Api.Answer(HttpMethod.Get, "api/content/kinds", _ => FakeContentApi.Ok(new[]
        {
            new PostKindInfo { Key = "post.article", Title = "Article", UrlPrefix = "posts" },
            new PostKindInfo { Key = "post.recipe", Title = "Recipe", UrlPrefix = "recipes" },
        }));
        Api.Answer(HttpMethod.Get, "api/content/categories", _ => FakeContentApi.Ok(new[]
        {
            new CategoryDto { Id = "local", PressId = "daily", Name = "local", NameEn = "Local", NameAr = "محليات" },
            new CategoryDto { Id = "food", PressId = "weekly", Name = "food", NameEn = "Food", NameAr = "طعام" },
        }));
        Api.Answer(HttpMethod.Get, "api/content/presses", _ => FakeContentApi.Ok(new[]
        {
            new PressDto { Id = "daily", Name = "Daily" }, new PressDto { Id = "weekly", Name = "Weekly" },
        }));
        Api.Answer(HttpMethod.Get, "api/content/kinds/settings", _ => FakeContentApi.Ok(Array.Empty<PostKindSettingsDto>()));
    }

    private void StudioInMenu() => _menus.Zone("main").Returns(
        [new MenuNode(new MenuItem("cd", MenuItemKinds.Link, "main", "Designs", "contentdesigner"), [])]);

    private void Posts(params PostSummary[] posts) => Views(new() { ["Mine"] = posts });

    /// <summary>The lists by view: an editor's beside the user's own.</summary>
    private void Views(Dictionary<string, PostSummary[]> views) => Api.Answer(HttpMethod.Get, "api/content/posts", request =>
    {
        var view = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["view"] ?? "";
        return FakeContentApi.Ok(views.GetValueOrDefault(view) ?? []);
    });

    private void Work(params object[] items) =>
        Api.Answer(HttpMethod.Get, "api/my-work", _ => FakeContentApi.Ok(new { items, total = items.Length, shiftIds = Array.Empty<string>() }));

    private static PostSummary Summary(int id, PostState state, string? assignee = null, int daysAgo = 0) => new()
    {
        Id = id, Title = $"Post {id}", PostKind = "post.article", PressId = "daily", CategoryId = "local", OwnerId = "u-me", State = state,
        AssigneeId = assignee, UpdatedAt = DateTimeOffset.Now.AddDays(-daysAgo),
    };

    private static string? GroupText(IRenderedComponent<Desk> desk, string group) =>
        desk.FindAll($"[data-desk-group={group}]").FirstOrDefault()?.TextContent;

    [Fact]
    public void Posts_are_grouped_by_what_the_writer_has_to_do()
    {
        Posts(Summary(1, PostState.Draft), Summary(2, PostState.Submitted), Summary(3, PostState.InReview, "u-owner"),
            Summary(4, PostState.Published), Summary(5, PostState.Published, daysAgo: 9));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "drafts").ShouldNotBeNull().ShouldContain("Post 1"));
        var waiting = GroupText(desk, "waiting").ShouldNotBeNull();
        waiting.ShouldContain("while they are on a shift");
        waiting.ShouldContain("Mona Owner is reviewing it");
        var done = GroupText(desk, "done").ShouldNotBeNull();
        done.ShouldContain("Post 4");
        done.ShouldNotContain("Post 5");
        GroupText(desk, "returned").ShouldBeNull();
    }

    private static readonly Guid Sport = Guid.NewGuid(), News = Guid.NewGuid();

    private PostSummary Sent(Guid? unit, int id = 2) { var p = Summary(id, PostState.Submitted); p.UnitId = unit; return p; }

    [Fact]
    public void A_post_waiting_for_a_reviewer_says_so_when_no_shift_runs_in_its_unit()
    {
        Posts(Sent(Sport));
        Api.Answer(HttpMethod.Get, "api/shifts/shifts/staffed-units", _ => FakeContentApi.Ok(new[] { News }));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "waiting").ShouldNotBeNull().ShouldContain("No shift is running in its unit now"));
    }

    [Fact]
    public void A_post_keeps_the_usual_text_when_its_unit_has_someone_on_shift()
    {
        Posts(Sent(Sport));
        Api.Answer(HttpMethod.Get, "api/shifts/shifts/staffed-units", _ => FakeContentApi.Ok(new[] { Sport }));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "waiting").ShouldNotBeNull().ShouldContain("while they are on a shift"));
        GroupText(desk, "waiting")!.ShouldNotContain("No shift is running");
    }

    [Fact]
    public void Nothing_is_claimed_when_shifts_does_not_answer_or_the_post_has_no_unit()
    {
        Posts(Sent(Sport), Sent(null, 3));
        Api.Answer(HttpMethod.Get, "api/shifts/shifts/staffed-units", _ => new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));

        var desk = Render<Desk>();
        desk.WaitForAssertion(() => GroupText(desk, "waiting").ShouldNotBeNull().ShouldContain("while they are on a shift"));
        GroupText(desk, "waiting")!.ShouldNotContain("No shift is running");

        Api.Answer(HttpMethod.Get, "api/shifts/shifts/staffed-units", _ => FakeContentApi.Ok(new[] { News }));
        desk.Find("button.mud-button-text").Click(); // Refresh: now Shifts answers, but the second post has no unit
        desk.WaitForAssertion(() => GroupText(desk, "waiting")!.ShouldContain("No shift is running in its unit now"));
        System.Text.RegularExpressions.Regex.Matches(GroupText(desk, "waiting")!, "No shift is running").Count.ShouldBe(1);
    }

    [Fact]
    public void An_editor_sees_what_waits_for_their_review_and_what_is_ready_to_publish()
    {
        PostSummary Of(int id, PostState state, string? assignee = null) { var p = Summary(id, state, assignee); p.OwnerId = "u-owner"; return p; }
        Views(new()
        {
            ["Mine"] = [Summary(1, PostState.Submitted)],
            ["Queue"] = [Summary(1, PostState.Submitted), Of(2, PostState.Submitted)],
            ["Review"] = [Of(3, PostState.InReview, "u-me")],
            ["Desk"] = [Of(4, PostState.Approved), Of(5, PostState.Scheduled)],
        });

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "review").ShouldNotBeNull().ShouldContain("Written by Mona Owner"));
        var review = GroupText(desk, "review")!;
        review.IndexOf("Post 3", StringComparison.Ordinal).ShouldBeLessThan(review.IndexOf("Post 2", StringComparison.Ordinal)); // theirs first
        review.ShouldNotContain("Post 1"); // their own waits for someone else
        GroupText(desk, "waiting").ShouldNotBeNull().ShouldContain("Post 1");
        var publish = GroupText(desk, "publish").ShouldNotBeNull();
        publish.ShouldContain("Post 4");
        publish.ShouldNotContain("Post 5"); // it has its time already
    }

    [Fact]
    public void The_desk_sees_posts_that_wait_too_long_for_someone_else()
    {
        PostSummary Of(int id, PostState state) { var p = Summary(id, state, daysAgo: 2); p.OwnerId = "u-owner"; return p; }
        Views(new()
        {
            ["Queue"] = [Of(2, PostState.Submitted)],
            ["Stuck"] = [Of(2, PostState.Submitted), Of(6, PostState.Accepted)],
        });

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "stuck").ShouldNotBeNull().ShouldContain("Post 6"));
        GroupText(desk, "stuck")!.ShouldNotContain("Post 2"); // already in their review group
    }

    [Fact]
    public void A_kind_goes_by_the_name_the_tenant_gave_it_in_the_users_language()
    {
        UseCulture("ar");
        Api.Answer(HttpMethod.Get, "api/content/kinds/settings", _ => FakeContentApi.Ok(new[]
        {
            new PostKindSettingsDto { Kind = "post.recipe", PressIds = [], Names = new Dictionary<string, string> { ["ar"] = "وصفة طعام", ["en"] = "Dish" } },
        }));
        Posts(Summary(1, PostState.Draft), new PostSummary { Id = 2, Title = "كشري", PostKind = "post.recipe", PressId = "weekly", CategoryId = "food", OwnerId = "u-me", State = PostState.Draft, UpdatedAt = DateTimeOffset.Now });

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "drafts").ShouldNotBeNull());
        desk.FindAll("button").First(b => b.TextContent.Contains("منشور جديد")).Click();
        desk.WaitForAssertion(() => desk.FindAll("option").Select(o => o.TextContent).ShouldContain("وصفة طعام"));
    }

    [Fact]
    public void A_returned_post_says_what_was_asked_for()
    {
        Posts(Summary(PostId, PostState.Returned));
        ServePost(Post(p => p.History =
        [
            new PostEventDto { Action = "returned", Detail = "Too long", At = DateTimeOffset.Now.AddDays(-2) },
            new PostEventDto { Action = "submitted", At = DateTimeOffset.Now.AddDays(-1) },
            new PostEventDto { Action = "returned", Detail = "Add a source", At = DateTimeOffset.Now },
        ]));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "returned").ShouldNotBeNull().ShouldContain("Asked for: Add a source"));
    }

    [Fact]
    public void Tasks_are_the_contents_to_work_on_the_nearest_deadline_first_and_the_rest_is_a_link()
    {
        object Item(string id, string page, DateTimeOffset? due) => new
        {
            item = new { moduleId = "content", type = "Content", id }, title = id, state = "draft", page, dueAt = due,
        };
        Work(Item("Later", "contents/items/a", DateTimeOffset.Now.AddDays(3)), Item("Overdue", "contents/items/b", DateTimeOffset.Now.AddHours(-1)),
            Item("Project", "newsroom/projects/c", null));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "tasks").ShouldNotBeNull());
        var tasks = GroupText(desk, "tasks")!;
        tasks.IndexOf("Overdue", StringComparison.Ordinal).ShouldBeLessThan(tasks.IndexOf("Later", StringComparison.Ordinal));
        tasks.ShouldContain("Late: was due");
        tasks.ShouldNotContain("Project");
        desk.Find("a[href='my-work']").TextContent.ShouldContain("1");
    }

    [Fact]
    public void Without_my_work_the_posts_still_show()
    {
        Api.Answer(HttpMethod.Get, "api/my-work", _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        Posts(Summary(1, PostState.Draft));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "drafts").ShouldNotBeNull());
        desk.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, "contentdesigner/studio-new/1?workspace=writer&returnTo=contents%2Fdesk")]
    [InlineData(false, "contents/posts/1?returnTo=contents%2Fdesk")]
    public void A_draft_opens_to_be_written_in_the_studio_when_the_menu_has_it(bool studio, string address)
    {
        if (studio) StudioInMenu();
        Posts(Summary(1, PostState.Draft));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => desk.Find("[data-desk-group=drafts] a").GetAttribute("href").ShouldBe(address));
    }

    [Fact]
    public void A_new_post_asks_for_a_title_a_category_and_a_kind_and_opens_it()
    {
        StudioInMenu();
        Api.Answer(HttpMethod.Post, "api/content/posts", _ => new HttpResponseMessage(System.Net.HttpStatusCode.Created) { Content = System.Net.Http.Json.JsonContent.Create(Post()) });
        var desk = Render<Desk>();
        desk.WaitForAssertion(() => desk.Find(".ct-desk-new").HasAttribute("disabled").ShouldBeFalse());

        desk.Find(".ct-desk-new").Click();
        desk.WaitForAssertion(() => desk.Find("#ct-desk-title"));
        desk.FindAll("form input, form select, form textarea").Count.ShouldBe(3);
        desk.Find("#ct-desk-title").Change("  A garden opens ");
        desk.Find("#ct-desk-category").Change("local");
        desk.Find("form").Submit();

        var nav = Services.GetRequiredService<NavigationManager>();
        desk.WaitForAssertion(() => nav.Uri.ShouldEndWith($"contentdesigner/studio-new/{PostId}?workspace=writer&returnTo=contents%2Fdesk"));
        var sent = JsonDocument.Parse(Api.Calls.Single(c => c.Method == HttpMethod.Post).Body!).RootElement;
        sent.GetProperty("title").GetString().ShouldBe("A garden opens");
        sent.GetProperty("categoryId").GetString().ShouldBe("local");
        sent.GetProperty("postKind").GetString().ShouldBe("post.article");
    }

    [Fact]
    public void Only_the_kinds_the_categorys_press_offers_are_listed()
    {
        Api.Answer(HttpMethod.Get, "api/content/kinds/settings", _ => FakeContentApi.Ok(new[]
        {
            new PostKindSettingsDto { Kind = "post.recipe", PressIds = ["weekly"] },
        }));
        var desk = Render<Desk>();
        desk.WaitForAssertion(() => desk.Find(".ct-desk-new").HasAttribute("disabled").ShouldBeFalse());
        desk.Find(".ct-desk-new").Click();
        desk.WaitForAssertion(() => desk.Find("#ct-desk-category"));

        desk.Find("#ct-desk-category").Change("local");
        desk.FindAll("#ct-desk-kind option").Select(o => o.GetAttribute("value")).ShouldBe(["post.article"]);
        desk.Find("#ct-desk-category").Change("food");
        desk.FindAll("#ct-desk-kind option").Count.ShouldBe(2);
    }

    [Fact]
    public void In_Arabic_the_page_speaks_Arabic()
    {
        UseCulture("ar");
        Posts(Summary(1, PostState.Draft), Summary(2, PostState.Approved));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "drafts").ShouldNotBeNull().ShouldContain("مسوداتك"));
        GroupText(desk, "waiting")!.ShouldContain("ينتظر أن ينشره الديسك");
        desk.Find(".ct-desk-new").TextContent.ShouldBe("منشور جديد");
    }

    [Fact]
    public void An_editor_sees_the_corrections_asked_for_and_the_writer_what_became_of_theirs()
    {
        PostSummary Asked(int id, string owner, string? answer = null, int daysAgo = 0)
        {
            var post = Summary(id, PostState.Published, daysAgo: daysAgo);
            post.OwnerId = owner;
            post.Correction = new PostCorrectionDto { AskedAt = DateTimeOffset.Now, Note = $"Note {id}", Answer = answer, DeclinedAt = answer is null ? null : DateTimeOffset.Now };
            return post;
        }
        Views(new()
        {
            ["Mine"] = [Asked(1, "u-me", daysAgo: 20), Asked(2, "u-me", "It is right")],
            ["Corrections"] = [Asked(1, "u-me", daysAgo: 20), Asked(3, "u-owner")],
        });
        Work(new { item = new { moduleId = "content", type = "decision", id = "correction-3" }, title = "Correction", state = "open", page = "my-work/decisions/content/correction-3" });

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "corrections").ShouldNotBeNull().ShouldContain("Written by Mona Owner"));
        var corrections = GroupText(desk, "corrections")!;
        corrections.ShouldContain("Note 3");
        corrections.ShouldNotContain("Post 1"); // their own waits for someone else
        var done = GroupText(desk, "done").ShouldNotBeNull();
        done.ShouldContain("Post 1"); // old, but waiting
        done.ShouldContain("It waits for an editor");
        done.ShouldContain("The correction was declined: It is right");
    }

    [Fact]
    public void A_post_sent_back_for_its_correction_says_what_to_correct()
    {
        Posts(Summary(PostId, PostState.Returned));
        ServePost(Post(p => p.History = [new PostEventDto { Action = "returned for correction", Detail = "Fix the date", At = DateTimeOffset.Now }]));

        var desk = Render<Desk>();

        desk.WaitForAssertion(() => GroupText(desk, "returned").ShouldNotBeNull().ShouldContain("Asked for: Fix the date"));
    }
}
