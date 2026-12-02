using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ExistingNewsKeepSlugs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tenants that already published news keep {urlPrefix}/{slug} until an admin opts in (ExistingNewsKeepSlugsSql).
            foreach (var sql in ExistingNewsKeepSlugsSql.Up(t => t.StartsWith("content_") ? $"\"{t}\"" : $"\"content_{t}\"", c => $"\"{c}\"", "SYSTIMESTAMP"))
                migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var sql in ExistingNewsKeepSlugsSql.Down(t => t.StartsWith("content_") ? $"\"{t}\"" : $"\"content_{t}\"", c => $"\"{c}\""))
                migrationBuilder.Sql(sql);
        }
    }
}
