using soft.square.net.WebApi.Contracts.Decisions;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Corrections;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts.GetById;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>The body of <see cref="AskCorrection"/>. Its name is the OpenAPI schema name: keep it stable.</summary>
public sealed record CorrectionRequest(int Version, string? Note);

/// <summary>The body of <see cref="AnswerCorrection"/>. Its name is the OpenAPI schema name: keep it stable.</summary>
public sealed record CorrectionAnswer(int Version, bool Accept, string? Note = null);

/// <summary>POST /posts/{id}/correction: the owner of a published post asks the desk for a correction.</summary>
public sealed class AskCorrection : IPostEndpoint
{
    public static string Name => "AskPostCorrection";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/correction", HandleAsync)
            .RequireAuthorization() // the owner's, whatever they hold now
            .WithSummary("Ask for a correction of your published post, saying what is wrong; the published version stays.");

    private static async Task<Results<Ok<PostDetail>, ProblemHttpResult>> HandleAsync(int id, CorrectionRequest r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AskCorrectionCommand(id, r.Version, r.Note), ct)).ToOkResult();
}

/// <summary>POST /posts/{id}/correction/answer: send the post back to its owner to be corrected, or decline with a reason.</summary>
public sealed class AnswerCorrection : IPostEndpoint
{
    public static string Name => "AnswerPostCorrection";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapPost("/{id:int}/correction/answer", HandleAsync)
            .RequirePermission(ContentPermissions.Publish)
            .WithSummary("Answer a correction asked for: accept (the post goes back to its owner) or decline with a note; the published version stays.");

    private static async Task<Results<Ok<PostDetail>, ProblemHttpResult>> HandleAsync(int id, CorrectionAnswer r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AnswerCorrectionCommand(id, r.Version, r.Accept, r.Note), ct)).ToOkResult();
}

/// <summary>
/// The platform's decision routes (<see cref="DecisionTasks"/>), for the corrections asked for. The host's dialog calls them,
/// not a typed client, so they are not in the OpenAPI document. Who may not answer gets 404, by the platform's contract.
/// </summary>
public static class DecisionEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var decisions = app.MapGroup("/decisions/{id}").RequireAuthorization().ExcludeFromDescription();
        decisions.MapGet("", async (string id, ISender sender, CancellationToken ct) =>
            await FindAsync(id, sender, ct) is { } task ? Results.Ok(task) : Results.NotFound());
        decisions.MapPost("/answer", AnswerAsync);
    }

    private static async Task<DecisionTaskView?> FindAsync(string id, ISender sender, CancellationToken ct) =>
        CorrectionDecision.PostIdOf(id) is { } post && await sender.Send(new GetCorrectionDecisionQuery(post), ct) is { IsSuccess: true } found
            ? found.Value
            : null;

    private static async Task<IResult> AnswerAsync(string id, DecisionAnswerRequest answer, ISender sender, CancellationToken ct)
    {
        if (await FindAsync(id, sender, ct) is not { } task) return Results.NotFound();
        if (task.State != DecisionTaskState.Open) return Closed();
        if (CorrectionDecision.Problems(answer) is { Count: > 0 } errors)
            return Results.Json(new DecisionProblem(DecisionProblem.Invalid) { Errors = errors }, statusCode: StatusCodes.Status400BadRequest);
        var postId = CorrectionDecision.PostIdOf(id)!.Value;
        // The dialog shows no version: the answer is to the request, on the post as it is now.
        var post = await sender.Send(new GetPostByIdQuery(postId), ct);
        if (!post.IsSuccess) return Results.NotFound();
        var done = await sender.Send(new AnswerCorrectionCommand(postId, post.Value.Version, answer.Choice == CorrectionDecision.SendBack,
            CorrectionDecision.NoteOf(answer)), ct);
        if (done.IsSuccess) return Results.Ok(task with { State = DecisionTaskState.Answered, CanAnswer = false });
        return done.Status is Ardalis.Result.ResultStatus.Forbidden or Ardalis.Result.ResultStatus.NotFound ? Results.NotFound() : done.ToProblem();
    }

    private static IResult Closed() =>
        Results.Json(new DecisionProblem(DecisionProblem.Closed) { State = DecisionTaskState.Answered }, statusCode: StatusCodes.Status409Conflict);
}
