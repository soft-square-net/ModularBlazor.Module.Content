using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UseCases.Workflow;

/// <summary>
/// Content's answer to the platform's run-record check (<c>IRunRecordAccess</c>): true only when the caller may see the
/// record as Content's own pages decide it, and the record's stored run is that one. The two failures look the same.
/// </summary>
public sealed record MayViewRunQuery(string Type, string Id, string RunId) : IQuery<bool>;

public sealed class MayViewRunHandler(PostDetails posts) : IQueryHandler<MayViewRunQuery, bool>
{
    /// <summary>The only kind of record a run is started for here: <c>content:post:{id}</c>.</summary>
    public const string PostType = "post";

    public async ValueTask<bool> Handle(MayViewRunQuery query, CancellationToken ct) =>
        query.Type == PostType
        && int.TryParse(query.Id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
        && await posts.SeesRunAsync(id, query.RunId, ct);
}
