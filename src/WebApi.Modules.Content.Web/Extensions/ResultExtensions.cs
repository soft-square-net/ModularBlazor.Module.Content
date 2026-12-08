using Ardalis.Result;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using soft.square.net.WebApi.Modules.Content.UseCases.Publishing;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;

namespace soft.square.net.WebApi.Modules.Content.Web.Extensions;

/// <summary>
/// Turns a use case's Ardalis <see cref="Result{T}"/> into the HTTP response: the value on success, otherwise a
/// problem-details response with the result's messages as <c>detail</c>. The typed results keep the response type in
/// the OpenAPI document (Ok&lt;T&gt; is 200 with T, Created&lt;T&gt; is 201 with T).
/// </summary>
public static class ResultExtensions
{
    /// <summary>The extension member of a 422 that lists DynamicFields' problems.</summary>
    public const string ProblemsKey = "problems";

    /// <summary>The extension member of a 422 that lists what the publish checks found (<see cref="PublishCheckProblem"/>).</summary>
    public const string ChecksKey = "checks";

    public static Results<Ok<T>, ProblemHttpResult> ToOkResult<T>(this Result<T> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : result.ToProblem();

    public static Results<Created<T>, ProblemHttpResult> ToCreatedResult<T>(this Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value), result.Value) : result.ToProblem();

    /// <summary>
    /// The problem response; DynamicFields' problems with a content (<see cref="ProblemErrors"/>) are 422 with a
    /// <c>problems</c> list of <c>{ path, message, nodeId, code, args }</c>; what stopped a publish in the publish checks
    /// (<see cref="PublishCheckErrors"/>) is 422 with a <c>checks</c> list of
    /// <c>{ module, check, level, rule, message, fix, where }</c>.
    /// </summary>
    public static ProblemHttpResult ToProblem(this Ardalis.Result.IResult result) =>
        PublishCheckErrors.Of(result) is { Count: > 0 } checks
            ? TypedResults.Problem(detail: Detail(result), statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The publish checks stopped it.", extensions: new Dictionary<string, object?> { [ChecksKey] = checks })
        : ProblemErrors.Of(result) is { Count: > 0 } problems
            ? TypedResults.Problem(detail: Detail(result), statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The content is not valid.", extensions: new Dictionary<string, object?> { [ProblemsKey] = problems })
            : TypedResults.Problem(detail: Detail(result), statusCode: result.Status switch
        {
            ResultStatus.NotFound => StatusCodes.Status404NotFound,
            ResultStatus.Forbidden => StatusCodes.Status403Forbidden,
            ResultStatus.Unauthorized => StatusCodes.Status401Unauthorized,
            ResultStatus.Conflict => StatusCodes.Status409Conflict,
            ResultStatus.Invalid => StatusCodes.Status400BadRequest,
            ResultStatus.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        });

    private static string? Detail(Ardalis.Result.IResult result)
    {
        var messages = result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)).ToArray();
        return messages.Length == 0 ? null : string.Join("; ", messages);
    }
}
