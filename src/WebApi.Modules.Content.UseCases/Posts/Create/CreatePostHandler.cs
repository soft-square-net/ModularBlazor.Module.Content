using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Contents;
using soft.square.net.WebApi.Modules.Content.UseCases.Events;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Kinds;
using soft.square.net.WebApi.Modules.Content.Core.Common;
using soft.square.net.WebApi.Modules.Content.UseCases.RichText;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Create;

/// <summary>
/// A new draft; each child of its document becomes a shared content of the post (in the pipeline's start stage). One
/// transaction: the post and its contents, then <c>content.post-created.v1</c> (it needs the post's id, which the first
/// save gives).
/// </summary>
public sealed class CreatePostHandler(IReadRepository<Category> categories, IRepository<Post> posts, IContentStore store, PostDocumentSplit split,
    PostAccess access, PostDetails details, PostKindRules kinds, ContentEventPublisher events, RichTextGuard guard)
    : ICommandHandler<CreatePostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(CreatePostCommand command, CancellationToken ct)
    {
        string? keyHash = null;
        if (command.IdempotencyKey?.Trim() is { Length: > 0 } idempotencyKey)
        {
            if (idempotencyKey.Length > PostCreateKey.MaxLength)
                return Result<PostDetail>.Invalid(new ValidationError(nameof(command.IdempotencyKey),
                    Texts.T("An idempotency key has at most {0} characters.", PostCreateKey.MaxLength)));
            keyHash = PostCreateKey.Hash(idempotencyKey);
            // First of all: a repeat gets its post even when a new one could not be made now.
            if (await store.CreateKeyAsync(keyHash, ct) is { } made) return await MadeAsync(made, ct);
        }

        var category = await categories.GetByIdAsync(command.CategoryId, ct);
        if (category is null) return Result<PostDetail>.Conflict(Texts.T("Unknown category '{0}'.", command.CategoryId));

        var scopes = category.Scopes;
        var allowed = await access.RequireAsync(ContentPermissions.Author, scopes, "write in this category", ct);
        if (!allowed.IsSuccess) return allowed.As<PostDetail>();

        var others = new List<Category>();
        foreach (var id in (command.CategoryIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id) && id != category.Id).Distinct())
        {
            var other = await categories.GetByIdAsync(id, ct);
            if (other is null) return Result<PostDetail>.Conflict(Texts.T("Unknown category '{0}'.", id));
            var author = await access.RequireAsync(ContentPermissions.Author, other.Scopes,
                $"write in category '{other.Id}'", ct);
            if (!author.IsSuccess) return author.As<PostDetail>();
            others.Add(other);
        }

        var kind = await kinds.ForNewPostAsync(command.PostKind, ct);
        if (!kind.IsSuccess) return kind.As<PostDetail>();

        var settings = (await store.PostKindSettingsAsync(ct)).FirstOrDefault(s => s.Kind == kind.Value.Key);
        if (settings is not null && !settings.OfferedBy(category.PressId))
            return Result<PostDetail>.Invalid(new ValidationError(nameof(command.PostKind),
                Texts.T("The press of this category does not offer the content type '{0}'.", kind.Value.Key)));

        if (command.Document is { } sent && KindMismatch.Of(sent, kind.Value.Key) is { } mismatch)
            return Result<PostDetail>.Invalid(mismatch);

        // Without a document of its own, the post gets a root of its kind (the title as its headline; its text in the body
        // when the kind takes one, so it is rendered and checked like any other value, not kept beside the document).
        var given = command.Document;
        var text = command.Body;
        if (given is null)
        {
            var root = await kinds.NewRootAsync(kind.Value, command.Title, command.Body, ct, access.Me);
            if (!root.IsSuccess) return root.As<PostDetail>();
            given = root.Value;
            if (given.HasBody) text = "";
        }

        // The writer's own new post: nothing is refused, its rich text is cleaned.
        if (given is not null)
        {
            var cleaned = await guard.DocumentAsync(given, null, [], _ => Task.FromResult(RichTextLevel.Full), RichTextLevel.Full, ct);
            if (!cleaned.IsSuccess) return cleaned.As<PostDetail>();
            given = cleaned.Value;
        }

        var publicId = Post.NewPublicId();
        var (document, contents, created) = await split.CreateAsync(access.Me, category.PressId, category.Id, publicId, given, access.Now, ct, category.TermId);
        var post = Post.Create(access.Me, category, command.Title, text, access.Now, kind.Value.Key, document, contents, publicId, others);
        foreach (var content in created) store.Add(content);
        async Task WriteAsync()
        {
            await posts.AddAsync(post, ct); // the post and its contents
            events.PostCreated(post);
            if (keyHash is not null)
                store.Add(new PostCreateKey(command.IdempotencyKey!.Trim(), access.Me, post.Id, access.Now));
            await store.SaveChangesAsync(ct);
        }

        if (keyHash is null) await store.InTransactionAsync(WriteAsync, ct);
        else if (!await store.TryCreateOnceAsync(keyHash, WriteAsync, ct))
            return await MadeAsync((await store.CreateKeyAsync(keyHash, ct))!.Value, ct);
        return await details.GetAsync(post.Id, ct);
    }

    private async Task<Result<PostDetail>> MadeAsync((int PostId, string OwnerId) made, CancellationToken ct) =>
        made.OwnerId == access.Me
            ? await details.GetAsync(made.PostId, ct)
            : Result<PostDetail>.Conflict(Texts.T("Another user already created a post with this idempotency key."));
}
