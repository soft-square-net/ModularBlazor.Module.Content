using System.Net;
using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>
/// The field migrations page (proposal #22): the field is picked from the tenant's fields, a dry run shows each step's
/// problems and warnings, the migration can start only after a clean dry run of that field and a confirmation, and its
/// result is shown; in Arabic, the page's own words are Arabic.
/// </summary>
public sealed class FieldMigrationsPageTests : ContentPageHost
{
    private const string ListPath = "api/content/field-migrations";
    private const string DryRunPath = "api/content/field-migrations/block.quote/dry-run";
    private const string RunPath = "api/content/field-migrations/block.quote/run";

    private static FieldInUse Quote(FieldMigrationRunReport? lastRun = null) => new()
    {
        Field = "block.quote",
        LatestVersion = 2,
        Pending = lastRun is null,
        Versions = [new FieldVersionUse { Version = 1, Posts = 0, Contents = 3 }],
        LastRun = lastRun,
    };

    private static FieldInUse News() => new()
    {
        Field = "post.news",
        LatestVersion = 1,
        Pending = false,
        Versions = [new FieldVersionUse { Version = 1, Posts = 4, Contents = 0 }],
    };

    private static FieldMigrationDryRunReport DryRun(bool ok) => new()
    {
        Field = "block.quote",
        ToVersion = 2,
        Ok = ok,
        Posts = 2,
        Contents = 3,
        Steps =
        [
            new FieldMigrationStepReport
            {
                Version = 2, FromVersion = 1, Ops = 1, Valid = true, Samples = 3,
                Problems = ok ? [] : [new FieldMigrationProblem { Path = "/content/author", Message = "author is too short.", Subject = "post 12" }],
                Warnings = [new FieldMigrationProblem { Path = "/content/author", Message = "'author' already holds a value.", Subject = "content 0f8fad5b-d9cb-469f-a165-70867728950e" }],
            },
        ],
    };

    private static FieldMigrationRunReport Completed() => new()
    {
        Id = 1, Field = "block.quote", ToVersion = 2, State = "completed", StartedBy = "u-owner",
        StartedAt = DateTimeOffset.Parse("2026-12-08T09:00:00Z"), FinishedAt = DateTimeOffset.Parse("2026-12-08T09:01:00Z"),
        PostsScanned = 4, PostsChanged = 2, ContentsScanned = 3, ContentsChanged = 3, WarningCount = 0, Warnings = [], DryRun = DryRun(true),
    };

    private void ServeFields(params FieldInUse[] fields) => Api.Answer(HttpMethod.Get, ListPath, _ => FakeContentApi.Ok(fields));

    private IRenderedComponent<FieldMigrations> Open()
    {
        var page = Render<FieldMigrations>();
        page.WaitForAssertion(() => page.Find("#ct-migration-field"));
        return page;
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<FieldMigrations> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public void The_fields_are_picked_from_the_list_and_the_waiting_one_comes_first_and_is_chosen()
    {
        ServeFields(News(), Quote());

        var page = Open();

        var options = page.FindAll("#ct-migration-field option").Select(o => o.GetAttribute("value")).ToList();
        options.ShouldBe(["", "block.quote", "post.news"]);
        page.FindAll("input").ShouldBeEmpty(); // nothing is typed
        page.Find("#ct-migration-field").GetAttribute("value").ShouldBe("block.quote");
        page.Markup.ShouldContain("0 posts, 3 contents");
        Button(page, "Migrate").HasAttribute("disabled").ShouldBeTrue(); // no dry run yet
    }

    [Fact]
    public void A_dry_run_with_problems_shows_them_and_the_migration_cannot_start()
    {
        ServeFields(Quote());
        Api.Answer(HttpMethod.Post, DryRunPath, _ => FakeContentApi.Ok(DryRun(ok: false)));
        var page = Open();

        Button(page, "Dry run").Click();

        page.WaitForAssertion(() => page.Find(".ct-migration-dry-run"));
        page.Markup.ShouldContain("Problems found: the migration would stop before changing anything.");
        page.Markup.ShouldContain("author is too short.");
        page.Find(".ct-migration-dry-run a[href='contents/posts/12']").TextContent.ShouldBe("post 12");
        page.Find(".ct-migration-dry-run a[href='contents/items/0f8fad5b-d9cb-469f-a165-70867728950e']").TextContent.ShouldBe("content 0f8fad5b");
        Button(page, "Migrate").HasAttribute("disabled").ShouldBeTrue();
        Api.BodiesOf(HttpMethod.Post, RunPath).ShouldBeEmpty();
    }

    [Fact]
    public void A_clean_dry_run_then_a_confirmation_starts_the_migration_and_its_result_is_shown()
    {
        ServeFields(Quote());
        Api.Answer(HttpMethod.Post, DryRunPath, _ => FakeContentApi.Ok(DryRun(ok: true)));
        Api.Answer(HttpMethod.Post, RunPath, _ =>
        {
            ServeFields(Quote(Completed()));
            return FakeContentApi.Ok(Completed());
        });
        var page = Open();

        Button(page, "Dry run").Click();
        page.WaitForAssertion(() => page.Markup.ShouldContain("No problems: the migration can start."));
        Button(page, "Migrate").Click();
        page.Find("[role=alertdialog]").TextContent.ShouldContain("Move 2 posts and 3 contents of block.quote to version 2?");
        Api.BodiesOf(HttpMethod.Post, RunPath).ShouldBeEmpty(); // not before the confirmation
        Button(page, "Yes, migrate").Click();

        page.WaitForAssertion(() => page.Find(".ct-migration-run"));
        Api.BodiesOf(HttpMethod.Post, RunPath).Count().ShouldBe(1);
        var run = page.Find(".ct-migration-run");
        run.TextContent.ShouldContain("Completed");
        run.TextContent.ShouldContain("Posts changed");
        run.QuerySelectorAll(".ct-chip strong").Select(s => s.TextContent).ShouldContain("2");
    }

    [Fact]
    public void A_run_that_stopped_half_way_says_to_migrate_again()
    {
        var running = Completed();
        running.State = "running";
        running.FinishedAt = null;
        ServeFields(Quote(running));

        var page = Open();
        page.Find("#ct-migration-field").Change("block.quote");

        page.WaitForAssertion(() => page.Markup.ShouldContain("This migration stopped half way. Migrate again to go on from where it stopped."));
        page.Find(".ct-migration-run .ct-state").TextContent.ShouldBe("Stopped half way");
    }

    [Fact]
    public void In_Arabic_the_page_speaks_Arabic()
    {
        UseCulture("ar");
        ServeFields(Quote());

        var page = Open();

        Button(page, "محاكاة").ShouldNotBeNull();
        Button(page, "ترحيل").ShouldNotBeNull();
        page.Markup.ShouldContain("اختر حقلًا");
        page.Markup.ShouldContain("أحدث إصدار");
    }

    [Fact]
    public void A_refusal_is_shown()
    {
        Api.Answer(HttpMethod.Get, ListPath, _ => FakeContentApi.Problem(HttpStatusCode.Forbidden,
            new { status = 403, detail = "Field migrations need content.manage for the whole tenant." }));

        var page = Render<FieldMigrations>();

        page.WaitForAssertion(() => page.Find("[role=alert]").TextContent.ShouldContain("content.manage"));
    }
}
