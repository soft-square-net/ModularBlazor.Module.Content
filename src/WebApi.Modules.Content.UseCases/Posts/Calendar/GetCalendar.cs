using soft.square.net.WebApi.Modules.Content.Core;
using System.Linq.Expressions;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Posts.Calendar;

/// <summary>What a calendar entry marks: a post that comes out at its set time, or one that came out.</summary>
public static class CalendarEvents
{
    public const string Scheduled = "scheduled";
    public const string Published = "published";
}

/// <summary>One mark on the editorial calendar: a post and the day it is due out (<see cref="CalendarEvents"/>) or came out.</summary>
public sealed record CalendarEntry(int Id, string Title, string PostKind, string CategoryId, PostState State, DateTimeOffset At, string Event);

/// <summary>The posts due out or published in a time range; at most <see cref="MaxDays"/> days, so a month view is one call.</summary>
public sealed record GetCalendarQuery(DateTimeOffset From, DateTimeOffset To) : IQuery<Result<IReadOnlyList<CalendarEntry>>>
{
    public const int MaxDays = 62;
}

/// <summary>The posts of a range as the caller may see them: their own, and every post in the places they may accept, assign or publish.</summary>
public sealed class CalendarSpec : Specification<Post, CalendarRow>
{
    public CalendarSpec(DateTimeOffset from, DateTimeOffset to, Expression<Func<Post, bool>> who)
    {
        Query.Where(who);
        Query.Where(a => (a.PublishedAt != null && a.PublishedAt >= from && a.PublishedAt < to)
            || ((a.State == PostState.Scheduled || a.State == PostState.AwaitingDeskReapproval) && a.ScheduledFor != null && a.ScheduledFor >= from && a.ScheduledFor < to));
        Query.OrderBy(a => a.Id).Take(1000).AsNoTracking();
        Query.Select(a => new CalendarRow(a.Id, a.Title, a.PostKind, a.PrimaryCategoryId, a.State, a.PublishedAt, a.ScheduledFor));
    }
}

public sealed record CalendarRow(int Id, string Title, string PostKind, string CategoryId, PostState State, DateTimeOffset? PublishedAt, DateTimeOffset? ScheduledFor);

public sealed class GetCalendarHandler(IReadRepository<Post> reader, PostAccess access)
    : IQueryHandler<GetCalendarQuery, Result<IReadOnlyList<CalendarEntry>>>
{
    public async ValueTask<Result<IReadOnlyList<CalendarEntry>>> Handle(GetCalendarQuery query, CancellationToken ct)
    {
        var from = query.From.ToUniversalTime();
        var to = query.To.ToUniversalTime();
        if (to <= from) return Result<IReadOnlyList<CalendarEntry>>.Invalid(new ValidationError(nameof(query.To), Texts.T("The end of the range must come after its start.")));
        if (to - from > TimeSpan.FromDays(GetCalendarQuery.MaxDays)) to = from.AddDays(GetCalendarQuery.MaxDays);

        var me = access.Me;
        var rows = await reader.ListAsync(new CalendarSpec(from, to, a => a.OwnerId == me), ct);
        var scope = await access.ScopeFilterAsync([ContentPermissions.Accept, ContentPermissions.Assign, ContentPermissions.Publish], ct);
        if (scope is not null)
        {
            var seen = rows.Select(r => r.Id).ToHashSet();
            rows = [.. rows, .. (await reader.ListAsync(new CalendarSpec(from, to, scope), ct)).Where(r => !seen.Contains(r.Id))];
        }

        return Result.Success<IReadOnlyList<CalendarEntry>>([.. rows.Select(r => Entry(r, from, to)).Where(e => e is not null).Select(e => e!).OrderBy(e => e.At).ThenBy(e => e.Id)]);
    }

    /// <summary>Published in the range wins; otherwise a post still waiting for its time is marked at that time.</summary>
    private static CalendarEntry? Entry(CalendarRow r, DateTimeOffset from, DateTimeOffset to) =>
        r.PublishedAt is { } p && p >= from && p < to
            ? new CalendarEntry(r.Id, r.Title, r.PostKind, r.CategoryId, r.State, p, CalendarEvents.Published)
            : r.ScheduledFor is { } s && s >= from && s < to && r.State is PostState.Scheduled or PostState.AwaitingDeskReapproval
                ? new CalendarEntry(r.Id, r.Title, r.PostKind, r.CategoryId, r.State, s, CalendarEvents.Scheduled)
                : null;
}
