using soft.square.net.WebApi.Modules.Content.UseCases.Posts.Calendar;

namespace soft.square.net.WebApi.Modules.Content.Web.Posts;

/// <summary>GET /posts/calendar?from=&amp;to=: the posts due out or published in a range (62 days at most) that the caller may see.</summary>
public sealed class Calendar : IPostEndpoint
{
    public static string Name => "GetPostCalendar";

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder posts, string resourceSegment) =>
        posts.MapGet("/calendar", HandleAsync)
            .WithSummary("The editorial calendar: posts scheduled or published between from and to (at most 62 days). Own posts, and every post in the caller's accept, assign or publish scope.");

    private static async Task<Results<Ok<IReadOnlyList<CalendarEntry>>, ProblemHttpResult>> HandleAsync(DateTimeOffset from, DateTimeOffset to, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetCalendarQuery(from, to), ct)).ToOkResult();
}
