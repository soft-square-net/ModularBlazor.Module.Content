using Carter;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using soft.square.net.WebApi.Modules.Content.Web.Extensions;
using Authors = soft.square.net.WebApi.Modules.Content.Web.Authors;
using Categories = soft.square.net.WebApi.Modules.Content.Web.Categories;
using Contents = soft.square.net.WebApi.Modules.Content.Web.Contents;
using Fields = soft.square.net.WebApi.Modules.Content.Web.Fields;
using Posts = soft.square.net.WebApi.Modules.Content.Web.Posts;
using Presses = soft.square.net.WebApi.Modules.Content.Web.Presses;
using Workflow = soft.square.net.WebApi.Modules.Content.Web.Workflow;

namespace soft.square.net.WebApi.Modules.Content.Web;

/// <summary>
/// The module's route table, and its only Carter module (the runtime maps the Carter modules of the entry assembly,
/// under <c>/api/content</c>). Every endpoint is listed here once, in the order of the OpenAPI document. A new
/// endpoint: add its file under the resource folder, then one line here.
/// </summary>
public sealed class ContentRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        var content = app.MapGroup("").AddEndpointFilter<ContentProblemsFilter>();

        Presses.List.Map(content);
        Presses.Add.Map(content);
        Categories.List.Map(content);
        Categories.Add.Map(content);
        Authors.List.Map(content);
        Authors.Add.Map(content);
        Authors.Change.Map(content);
        Authors.ListPublic.Map(content);
        Posts.ListKinds.Map(content);
        Posts.SetKindUrlPattern.Map(content);
        Posts.ListKindSettings.Map(content);
        Posts.SetKindSettings.Map(content);
        Posts.ListPublicKinds.Map(content);
        Posts.MigratePostBodies.Map(content);
        Posts.RevertPostBodies.Map(content);
        Fields.ListFieldMigrations.Map(content);
        Fields.DryRunFieldMigration.Map(content);
        Fields.RunFieldMigration.Map(content);

        MapPosts(content.MapGroup("/posts"), "posts", documented: true);
        // Compatibility routes: the same handlers, left out of the OpenAPI document so generated clients only use /posts.
        MapPosts(content.MapGroup("/articles").ExcludeFromDescription(), "articles", documented: false);
        MapPosts(content.MapGroup("/works").ExcludeFromDescription(), "works", documented: false);
        Posts.ListPublished.Map(content);
        Posts.ListPublic.Map(content);
        Posts.Resolve.Map(content);
        Posts.GetPublished.Map(content);
        Posts.RenderPublishedPost.Map(content);
        Posts.RenderPreview.Map(content);

        Posts.DecisionEndpoints.Map(content);

        Contents.AssetWithdrawalEndpoints.Map(content);
        Contents.List.Map(content);
        Contents.Get.Map(content);
        Contents.GetRevision.Map(content);
        Contents.ListRevisions.Map(content);
        Contents.DiffRevisions.Map(content);
        Contents.RestoreRevision.Map(content);
        Contents.Create.Map(content);
        Contents.Edit.Map(content);
        Contents.Act.Map(content);
        Contents.Assign.Map(content);
        Contents.SetDue.Map(content);
        Contents.SetUnit.Map(content);
        Contents.Archive.Map(content);
        Contents.Delete.Map(content);
        Contents.GetPipeline.Map(content);
        Contents.PublishPipeline.Map(content);
        Contents.Events.Map(content);
        Contents.Lock.Map(content);
        Contents.RefreshLock.Map(content);
        Contents.Unlock.Map(content);
        Contents.ForceUnlock.Map(content);

        Workflow.GetSettings.Map(content);
        Workflow.SetSettings.Map(content);
        Workflow.RunCommand.Map(content);
        Workflow.GetProcessingTimes.Map(content);
        Workflow.SetPressProcessingTime.Map(content);
        Workflow.SetSectionProcessingTime.Map(content);
        Workflow.ResolveProcessingTime.Map(content);
        Workflow.RunRecord.Map(content);
    }

    private static void MapPosts(RouteGroupBuilder posts, string segment, bool documented)
    {
        Post<Posts.List>(posts, segment, documented);
        Post<Posts.Calendar>(posts, segment, documented);
        Post<Posts.GetById>(posts, segment, documented);
        Post<Posts.RenderPost>(posts, segment, documented);
        Post<Posts.Create>(posts, segment, documented);
        Post<Posts.Edit>(posts, segment, documented);
        Post<Posts.Submit>(posts, segment, documented);
        Post<Posts.Accept>(posts, segment, documented);
        Post<Posts.Assign>(posts, segment, documented);
        Post<Posts.Approve>(posts, segment, documented);
        Post<Posts.Return>(posts, segment, documented);
        Post<Posts.Transfer>(posts, segment, documented);
        Post<Posts.Schedule>(posts, segment, documented);
        Post<Posts.Unschedule>(posts, segment, documented);
        Post<Posts.Publish>(posts, segment, documented);
        Post<Posts.PublishAnyway>(posts, segment, documented);
        Post<Posts.Unpublish>(posts, segment, documented);
        Post<Posts.DeletePost>(posts, segment, documented);
        Post<Posts.SetUnpublishAt>(posts, segment, documented);
        Post<Posts.CreatePreviewLink>(posts, segment, documented);
        Post<Posts.RevokePreviewLink>(posts, segment, documented);
        Post<Posts.AskCorrection>(posts, segment, documented);
        Post<Posts.AnswerCorrection>(posts, segment, documented);
        Post<Posts.PublishDue>(posts, segment, documented);
        Post<Posts.Translate>(posts, segment, documented);
        Post<Posts.RemoveTranslation>(posts, segment, documented);
        Post<Posts.ReleaseTranslation>(posts, segment, documented);
        Post<Posts.AttachContent>(posts, segment, documented);
        Post<Posts.DetachContent>(posts, segment, documented);
        Post<Posts.ReorderContents>(posts, segment, documented);
        Post<Posts.SetSlugs>(posts, segment, documented);
        Post<Posts.SetCategories>(posts, segment, documented);
        Post<Posts.SetUnit>(posts, segment, documented);
        Post<Posts.SetRoot>(posts, segment, documented);
        Post<Posts.ListRevisions>(posts, segment, documented);
        Post<Posts.DiffRevisions>(posts, segment, documented);
        Post<Posts.RevisionTreeEndpoint>(posts, segment, documented);
        Post<Posts.RestoreRevision>(posts, segment, documented);
        Post<Posts.Events>(posts, segment, documented);
        Post<Posts.ListPostComments>(posts, segment, documented);
        Post<Posts.AddPostComment>(posts, segment, documented);
        Post<Posts.ResolvePostComment>(posts, segment, documented);
    }

    private static void Post<TEndpoint>(RouteGroupBuilder posts, string segment, bool documented) where TEndpoint : IPostEndpoint
    {
        var endpoint = TEndpoint.Map(posts, segment);
        if (documented) endpoint.WithName("Content_" + TEndpoint.Name);
    }
}
