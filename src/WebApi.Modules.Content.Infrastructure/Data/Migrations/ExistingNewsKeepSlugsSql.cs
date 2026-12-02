namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations;

/// <summary>
/// The data step of the <c>ExistingNewsKeepSlugs</c> migration, the same on every engine (only names and the clock are
/// written differently). News is dated by default (<c>UrlPatterns.DefaultFor</c>), but a tenant that already published
/// news keeps <c>{urlPrefix}/{slug}</c> until an admin opts in on the post kinds page: every such tenant gets an explicit
/// <c>post_kind_urls</c> row for <c>post.news</c> with that pattern. A tenant that never published news gets no row, so
/// its news is dated.
/// <para>
/// A news post counts as published when it is live, has a first publish date, or its history says it was published
/// (the first publish date is backfilled at startup, after this runs). It runs once per database: an admin who later
/// resets the pattern to the default (which removes the row) is never seeded again.
/// </para>
/// Down removes only the rows this step wrote and nobody changed since (<see cref="By"/>, version 1).
/// </summary>
internal static class ExistingNewsKeepSlugsSql
{
    /// <summary>Who the seeded rows are by, as the kinds page shows it.</summary>
    public const string By = "content:existing-news";

    /// <param name="table">Quotes a table of the module with its schema or prefix.</param>
    /// <param name="column">Quotes a column name.</param>
    /// <param name="now">The engine's expression for the current time, for <c>UpdatedAt</c>.</param>
    public static IEnumerable<string> Up(Func<string, string> table, Func<string, string> column, string now)
    {
        string C(string name) => column(name);
        yield return
            $"INSERT INTO {table("post_kind_urls")} ({C("TenantId")}, {C("Kind")}, {C("Pattern")}, {C("UpdatedBy")}, {C("UpdatedAt")}, {C("Version")}) " +
            $"SELECT DISTINCT a.{C("TenantId")}, 'post.news', '{{urlPrefix}}/{{slug}}', '{By}', {now}, 1 " +
            $"FROM {table("articles")} a " +
            $"WHERE a.{C("Type")} = 'post.news' " +
            $"AND (a.{C("PublishedAt")} IS NOT NULL OR a.{C("FirstPublishedAt")} IS NOT NULL " +
            $"OR EXISTS (SELECT 1 FROM {table("article_history")} h WHERE h.{C("ArticleId")} = a.{C("Id")} " +
            $"AND h.{C("Action")} IN ('published', 'published (scheduled)'))) " +
            $"AND NOT EXISTS (SELECT 1 FROM {table("post_kind_urls")} k WHERE k.{C("TenantId")} = a.{C("TenantId")} AND k.{C("Kind")} = 'post.news')";
    }

    public static IEnumerable<string> Down(Func<string, string> table, Func<string, string> column)
    {
        yield return $"DELETE FROM {table("post_kind_urls")} WHERE {column("Kind")} = 'post.news' AND {column("UpdatedBy")} = '{By}' AND {column("Version")} = 1";
    }
}
