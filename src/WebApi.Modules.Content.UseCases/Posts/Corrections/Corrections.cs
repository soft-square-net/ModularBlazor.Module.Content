using System.Text.Json;
using soft.square.net.WebApi.Contracts.Decisions;
using soft.square.net.WebApi.Modules.Content.Core;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Corrections;

/// <summary>The owner of a published post, who cannot edit it any more, asks the desk for a correction.</summary>
public sealed record AskCorrectionCommand(int Id, int Version, string? Note) : ICommand<Result<PostDetail>>;

public sealed class AskCorrectionHandler(PostChanges changes, PostAccess access, WorkflowSwitch workflow)
    : ICommandHandler<AskCorrectionCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(AskCorrectionCommand command, CancellationToken ct)
    {
        if (CorrectionNotes.Problem(command.Note, Texts.T("Say what is wrong.")) is { } problem)
            return Result<PostDetail>.Invalid(new ValidationError(problem));
        return await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            if (post.OwnerId != access.Me) return Result.Forbidden(Texts.T("Only the owner asks for a correction."));
            var manual = await workflow.RequireManualAsync(post, "return", ct);
            if (!manual.IsSuccess) return manual;
            post.AskCorrection(access.Me, command.Note!, access.Now);
            return Result.Success();
        }, ct);
    }
}

/// <summary>
/// Whoever may publish the post answers the correction asked for: it goes back to its owner to be corrected, or stays as it
/// is with a reason. Readers keep the live version either way.
/// </summary>
/// <param name="Note">Needed to decline; with an accepted one, what the desk adds to the owner's words.</param>
public sealed record AnswerCorrectionCommand(int Id, int Version, bool Accept, string? Note) : ICommand<Result<PostDetail>>;

public sealed class AnswerCorrectionHandler(PostChanges changes, PostAccess access, WorkflowSwitch workflow)
    : ICommandHandler<AnswerCorrectionCommand, Result<PostDetail>>
{
    public async ValueTask<Result<PostDetail>> Handle(AnswerCorrectionCommand command, CancellationToken ct)
    {
        if ((!command.Accept || !string.IsNullOrWhiteSpace(command.Note))
            && CorrectionNotes.Problem(command.Note, Texts.T("Say why the correction is declined.")) is { } problem)
            return Result<PostDetail>.Invalid(new ValidationError(problem));
        return await changes.ChangeAsync(command.Id, command.Version, async post =>
        {
            var desk = await access.RequireAsync(ContentPermissions.Publish, post.Scopes, "answer a correction in this category now", ct);
            if (!desk.IsSuccess) return desk;
            var manual = await workflow.RequireManualAsync(post, "return", ct);
            if (!manual.IsSuccess) return manual;
            if (command.Accept) post.AcceptCorrection(access.Me, command.Note, access.Now);
            else post.DeclineCorrection(access.Me, command.Note!, access.Now);
            return Result.Success();
        }, ct, showResult: true);
    }
}

internal static class CorrectionNotes
{
    public static string? Problem(string? note, string missing) =>
        string.IsNullOrWhiteSpace(note) ? missing
        : note.Trim().Length > Post.MaxNote ? Texts.T("A note is at most {0} characters.", Post.MaxNote)
        : null;
}

/// <summary>
/// The correction asked for as a decision task of the platform (<c>content:decision:correction-{postId}</c>): "My work"
/// lists it for everyone who may publish the post, tells them as it is asked, and opens the host's dialog, which reads and
/// answers it here.
/// </summary>
public static class CorrectionDecision
{
    private const string IdPrefix = "correction-";
    public const string SendBack = "send-back";
    public const string Decline = "decline";
    /// <summary>The dialog's one field: what the desk says to the writer.</summary>
    public const string NoteField = "note";

    public static string IdOf(int postId) => IdPrefix + postId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static int? PostIdOf(string id) =>
        id.StartsWith(IdPrefix, StringComparison.Ordinal)
        && int.TryParse(id.AsSpan(IdPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var post)
            ? post
            : null;

    private static Dictionary<string, string> Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    public static IReadOnlyDictionary<string, string> Titles(string post) => Text($"Correction asked for: {post}", $"طلب تصحيح: {post}");

    private static readonly IReadOnlyList<DecisionChoice> Choices =
    [
        new(SendBack, Text("Send it back to be corrected", "أعده إلى الكاتب ليصححه")),
        new(Decline, Text("Decline", "ارفض الطلب")) { Destructive = true }
    ];

    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = new Dictionary<string, object>
        {
            [NoteField] = new Dictionary<string, object>
            {
                ["type"] = "string", ["maxLength"] = Post.MaxNote, ["x-multiline"] = true,
                ["x-titles"] = Text("Note to the writer", "ملاحظة للكاتب"),
                ["x-descriptions"] = Text("Needed when you decline.", "مطلوبة عند الرفض.")
            }
        }
    });

    public static DecisionTaskView View(int postId, string title, string note, DecisionTaskState state) =>
        new(IdOf(postId), Titles(title), Choices, state)
        {
            Messages = Text(note, note),
            Schema = Schema,
            CanAnswer = state == DecisionTaskState.Open
        };

    /// <summary>Everyone who may publish the post, but the writer who asked.</summary>
    public static ApproverRule Approvers(IReadOnlyCollection<string> scopes, string askedBy) =>
        new(ContentPermissions.Publish, [[.. scopes.Take(ApproverRule.MaxScopes)]]) { Excluded = [askedBy] };

    /// <summary>What is wrong with an answer, by the dialog's codes; empty when it fits.</summary>
    public static IReadOnlyList<DecisionFieldError> Problems(DecisionAnswerRequest? answer)
    {
        if (answer?.Choice is not (SendBack or Decline)) return [new(DecisionFieldError.ChoiceField, "unknown-choice")];
        DecisionSchema.TryRead(Schema, out var fields, out _);
        var errors = DecisionSchema.Validate(fields, answer.Fields);
        return errors.Count == 0 && answer.Choice == Decline && NoteOf(answer) is null ? [new(NoteField, "required")] : errors;
    }

    public static string? NoteOf(DecisionAnswerRequest answer) =>
        answer.Fields is { ValueKind: JsonValueKind.Object } fields && fields.TryGetProperty(NoteField, out var note)
        && note.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(note.GetString()) ? note.GetString() : null;
}

/// <summary>The task as the host's dialog reads it; not found for anyone who may not answer it.</summary>
public sealed record GetCorrectionDecisionQuery(int PostId) : IQuery<Result<DecisionTaskView>>;

public sealed class GetCorrectionDecisionHandler(IReadRepository<Post> posts, PostAccess access)
    : IQueryHandler<GetCorrectionDecisionQuery, Result<DecisionTaskView>>
{
    public async ValueTask<Result<DecisionTaskView>> Handle(GetCorrectionDecisionQuery query, CancellationToken ct) =>
        await posts.FirstOrDefaultAsync(new PostByIdReadSpec(query.PostId), ct) is { CorrectionNote: { } note } post
        && await access.HasAsync(ContentPermissions.Publish, post.Scopes, ct)
            ? CorrectionDecision.View(post.Id, post.Title, note, post.HasOpenCorrection ? DecisionTaskState.Open : DecisionTaskState.Cancelled)
            : PostNotFound(query.PostId);

    private static Result<DecisionTaskView> PostNotFound(int id) => Result<DecisionTaskView>.NotFound(Texts.T("Post {0} was not found.", id));
}
