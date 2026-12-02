using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class ExistingNewsKeepSlugs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tenants that already published news keep {urlPrefix}/{slug} until an admin opts in (ExistingNewsKeepSlugsSql).
            foreach (var sql in ExistingNewsKeepSlugsSql.Up(t => $"content.\"{t}\"", c => $"\"{c}\"", "CURRENT_TIMESTAMP"))
                migrationBuilder.Sql(sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var sql in ExistingNewsKeepSlugsSql.Down(t => $"content.\"{t}\"", c => $"\"{c}\""))
                migrationBuilder.Sql(sql);
        }
    }
}
