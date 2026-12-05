using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.Core.ContentAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PipelineAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.RichText;

/// <summary>
/// What the caller may do to rich text now: <see cref="ContentPermissions.RichTextFull"/> or
/// <see cref="ContentPermissions.RichTextBasic"/> on the scopes (standing or shift grants), and the writer's rule: whoever
/// writes their own work may format all of it until it is submitted. For a content: its creator or assignee while it is in
/// a work stage; for a post's own values and translations: its owner while the owner may still edit the post.
/// </summary>
public sealed class RichTextRights(PostAccess access, ContentPipelines pipelines, IOptions<ContentOptions> options)
{
    /// <summary>What the grants on these scopes give (full implies basic).</summary>
    public async Task<RichTextLevel> GrantedAsync(IReadOnlyCollection<string> scopes, CancellationToken ct) =>
        await access.HasAsync(ContentPermissions.RichTextFull, scopes, ct) ? RichTextLevel.Full
        : await access.HasAsync(ContentPermissions.RichTextBasic, scopes, ct) ? RichTextLevel.Basic
        : RichTextLevel.None;

    public async Task<RichTextLevel> ForContentAsync(ContentItem content, CancellationToken ct)
    {
        if (content.CreatedBy == access.Me || content.AssigneeId == access.Me)
        {
            var stage = ContentPipelines.StageOf(await pipelines.CurrentAsync(ct), content);
            if (stage.Kind == StageKind.Work) return RichTextLevel.Full;
        }
        return await GrantedAsync(content.Scopes, ct);
    }

    public async Task<RichTextLevel> ForPostAsync(Post post, CancellationToken ct) =>
        IsOwnWork(post) ? RichTextLevel.Full : await GrantedAsync(post.Scopes, ct);

    /// <summary>The caller's own post, while its owner may still edit it.</summary>
    public bool IsOwnWork(Post post) => post.OwnerId == access.Me && post.OwnerMayEdit(access.Now, options.Value.OwnerEditWindow);

    /// <summary>The wire form of a level: <c>none</c>, <c>basic</c> or <c>full</c>.</summary>
    public static string Name(RichTextLevel level) => level switch
    {
        RichTextLevel.Full => "full",
        RichTextLevel.Basic => "basic",
        _ => "none"
    };
}
