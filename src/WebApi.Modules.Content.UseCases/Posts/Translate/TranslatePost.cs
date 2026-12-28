using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Modules.Content.UseCases.RichText;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Translate;

/// <summary>
/// Add or replace a Post's translation into one language. The caller checks it against the fields first (the
/// DynamicFields translate dialog does); Contents checks its structure against the document. Who may: whoever may edit
/// the Post now (its owner, its assigned reviewer on shift, or Desk), without changing its workflow state.
/// <para>
/// On a published Post whose live version is the current one the translation would reach readers at once, so it is
/// saved <b>held</b> and the publish checks are asked about that language at the version saved
/// (<see cref="ReleasePostTranslationHandler"/>): it goes live when they pass; when they stop it, only that language
/// waits (<c>heldTranslations</c>) and readers keep what they had in it. <c>POST .../translations/{language}/publish</c>
/// asks again, says what stops it, and takes an override. With <c>HoldUntil</c> (an embargo) it is held on purpose until
/// that time: the clock releases it then, its checks permitting; whoever may translate can release it earlier.
/// </para>
/// </summary>
public sealed record TranslatePostCommand(int Id, int Version, string Language,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, TranslatedText>> Nodes, DateTimeOffset? HoldUntil = null)
    : ICommand<Result<PostDetail>>;

/// <summary>Remove a Post's translation into one language; the same people as <see cref="TranslatePostCommand"/>.</summary>
public sealed record RemovePostTranslationCommand(int Id, int Version, string Language) : ICommand<Result<PostDetail>>;

public sealed class TranslatePostHandler(PostChanges changes, PostTranslators translators, PublishGate gate,
    ReleasePostTranslationHandler release, RichTextRights richText, RichTextGuard guard)
    : ICommandHandler<TranslatePostCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(TranslatePostCommand command, CancellationToken ct)
    {
        var held = false;
        var saved = await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var allowed = await translators.MayTranslateAsync(post, ct);
            if (!allowed.IsSuccess) return allowed;
            var nodes = await guard.TranslationAsync(post, command.Language ?? "", command.Nodes, await richText.ForPostAsync(post, ct), ct);
            if (!nodes.IsSuccess) return nodes.AsResult();
            held = post.TranslationsGoLive && (gate.Active || command.HoldUntil is not null);
            post.Translate(translators.Me, command.Language ?? "", nodes.Value, translators.Now, hold: held, releaseAt: command.HoldUntil);
            return Result.Success();
        }, ct);
        if (!saved.IsSuccess || !held || !saved.Value.HeldTranslations.Contains(command.Language!.Trim(), StringComparer.OrdinalIgnoreCase))
            return saved;
        if (command.HoldUntil is not null) return saved; // an embargo: the clock releases it at that time
        // Saved and held: it goes live if its checks pass now. Whatever stops it, the translation stays saved and held.
        var live = await release.Handle(new ReleasePostTranslationCommand(command.Id, saved.Value.Version, command.Language!), ct);
        return live.IsSuccess ? live : saved;
    }
}

/// <summary>
/// A held translation goes live: the publish checks are asked about that language at the current version
/// (<see cref="PublishGate"/>); with <paramref name="OverrideReason"/> it goes live anyway when they stop it
/// (<see cref="ContentPermissions.PublishOverride"/>, kept in the history). The same people as
/// <see cref="TranslatePostCommand"/>.
/// </summary>
public sealed record ReleasePostTranslationCommand(int Id, int Version, string Language, string? OverrideReason = null)
    : ICommand<Result<PostDetail>>;

public sealed class ReleasePostTranslationHandler(PostChanges changes, PostTranslators translators, PublishGate gate)
    : ICommandHandler<ReleasePostTranslationCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(ReleasePostTranslationCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var allowed = await translators.MayTranslateAsync(post, ct);
            if (!allowed.IsSuccess) return allowed;
            var language = command.Language?.Trim() ?? "";
            if (!post.HeldTranslations.Contains(language, StringComparer.OrdinalIgnoreCase))
                return Result.Conflict(Texts.T("The Post's '{0}' translation is not waiting to go live.", language));
            var checks = await gate.CheckAsync(post, translators.Me, command.OverrideReason, ct, [language]);
            if (!checks.IsSuccess) return checks;
            post.ReleaseTranslation(translators.Me, language, translators.Now);
            return Result.Success();
        }, ct);
}

public sealed class RemovePostTranslationHandler(PostChanges changes, PostTranslators translators)
    : ICommandHandler<RemovePostTranslationCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(RemovePostTranslationCommand command, CancellationToken ct) =>
        await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var allowed = await translators.MayTranslateAsync(post, ct);
            if (!allowed.IsSuccess) return allowed;
            post.RemoveTranslation(translators.Me, command.Language ?? "", translators.Now);
            return Result.Success();
        }, ct);
}
