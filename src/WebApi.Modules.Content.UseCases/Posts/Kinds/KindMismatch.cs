using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;

/// <summary>
/// A post's URL, workflow and list page follow its kind, its rendering and structured data its document's root schema id:
/// the two are the same field. <see cref="PostDocument.LegacySchemaId"/> (a title and a body only) is no field and passes.
/// </summary>
internal static class KindMismatch
{
    public static ValidationError? Of(PostDocument document, string kind)
    {
        var schema = document.SchemaId?.Trim();
        return string.IsNullOrEmpty(schema) || schema == kind || schema == PostDocument.LegacySchemaId
            ? null // an empty one is refused by the document's own rules
            : new ValidationError(nameof(Post.SchemaId),
                Texts.T("The document is made of '{0}', but the post is of kind '{1}': its root schema id must be the kind.", schema, kind));
    }
}
