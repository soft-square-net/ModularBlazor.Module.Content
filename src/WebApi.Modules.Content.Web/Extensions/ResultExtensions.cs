using Ardalis.Result;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using soft.square.net.WebApi.Modules.Content.Core;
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
    public static ProblemHttpResult ToProblem(this Ardalis.Result.IResult result)
    {
        if (PublishCheckErrors.Of(result) is { Count: > 0 } checks)
            return TypedResults.Problem(detail: Detail(result), statusCode: StatusCodes.Status422UnprocessableEntity,
                title: Texts.T("The publish checks stopped it."), extensions: new Dictionary<string, object?> { [ChecksKey] = checks });
        if (ProblemErrors.Of(result) is { Count: > 0 } problems)
            return TypedResults.Problem(detail: Detail(result), statusCode: StatusCodes.Status422UnprocessableEntity,
                title: Texts.T("The content is not valid."), extensions: new Dictionary<string, object?> { [ProblemsKey] = problems });
        var status = result.Status switch
        {
            ResultStatus.NotFound => StatusCodes.Status404NotFound,
            ResultStatus.Forbidden => StatusCodes.Status403Forbidden,
            ResultStatus.Unauthorized => StatusCodes.Status401Unauthorized,
            ResultStatus.Conflict => StatusCodes.Status409Conflict,
            ResultStatus.Invalid => StatusCodes.Status400BadRequest,
            ResultStatus.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        };
        return TypedResults.Problem(detail: Detail(result), statusCode: status, title: Title(status));
    }

    /// <summary>
    /// The title of a problem with no title of its own, in the request's language: ASP.NET's default ("Not Found", …) is
    /// always English.
    /// </summary>
    public static string Title(int status) => status switch
    {
        StatusCodes.Status400BadRequest => Texts.T("The request is not valid."),
        StatusCodes.Status401Unauthorized => Texts.T("Sign in first."),
        StatusCodes.Status403Forbidden => Texts.T("You may not do this."),
        StatusCodes.Status404NotFound => Texts.T("It was not found."),
        StatusCodes.Status409Conflict => Texts.T("It changed meanwhile."),
        StatusCodes.Status503ServiceUnavailable => Texts.T("A service it needs is not available."),
        _ => Texts.T("Something went wrong on the server.")
    };

    private static string? Detail(Ardalis.Result.IResult result)
    {
        var messages = result.Errors.Concat(result.ValidationErrors.Select(e => e.ErrorMessage)).ToArray();
        return messages.Length == 0 ? null : string.Join("; ", messages);
    }
}
