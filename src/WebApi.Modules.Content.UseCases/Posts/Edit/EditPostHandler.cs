using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.UseCases.RichText;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Edit;

/// <summary>
/// A whole-document edit (today's editor): the owner, the assigned reviewer on shift, or Desk (<see cref="PostEditors"/>).
/// The document is split into the post's root values and its shared contents (<see cref="PostDocumentSplit"/>).
/// </summary>
public sealed class EditPostHandler(PostChanges changes, PostAccess access, PostEditors editors, PostDocumentSplit split,
    PostContents postContents, RichTextRights richText, RichTextGuard guard)
    : ICommandHandler<EditPostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(EditPostCommand edit, CancellationToken ct) =>
        await changes.ChangeAsync(edit.Id, edit.Version, async post =>
        {
            var role = await editors.RoleAsync(post, ct);
            if (!role.IsSuccess) return role.Status == ResultStatus.Forbidden ? Result.Forbidden([.. role.Errors]) : Result.Conflict([.. role.Errors]);
            var document = edit.Document;
            if (document is not null)
            {
                // A post stored before the check keeps the schema it has; no edit gives it another one.
                if (document.SchemaId?.Trim() != post.Working.SchemaId && KindMismatch.Of(document, post.PostKind) is { } mismatch)
                    return Result.Invalid(mismatch);
                // Each node is checked by what the caller may do in the content that holds it; the root and new nodes by the post.
                var contents = (await postContents.LoadAsync(post, ct)).Values.ToList();
                var postLevel = await richText.ForPostAsync(post, ct);
                var owners = RichTextNodes.Owners(contents);
                var cleaned = await guard.DocumentAsync(document, post.Working, contents.Select(c => c.Node),
                    async node => owners.TryGetValue(node.NodeId ?? "", out var content) ? await richText.ForContentAsync(content, ct) : postLevel,
                    postLevel, ct);
                if (!cleaned.IsSuccess) return cleaned.AsResult();
                document = cleaned.Value;
            }
            var change = await split.EditAsync(post, access.Me, edit.Title, edit.Body, document, access.Now, ct);
            post.Edit(role.Value, access.Me, access.Now, editors.EditWindow, change);
            return Result.Success();
        }, ct);
}
