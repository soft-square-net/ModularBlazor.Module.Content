using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class FieldMigrationRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_field_migration_runs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    FieldKey = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    ToVersion = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    StartedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Reason = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Phase = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    ContentsDone = table.Column<int>(type: "int", nullable: false),
                    LastPostId = table.Column<int>(type: "int", nullable: false),
                    ContentsScanned = table.Column<int>(type: "int", nullable: false),
                    ContentsChanged = table.Column<int>(type: "int", nullable: false),
                    PostsScanned = table.Column<int>(type: "int", nullable: false),
                    PostsChanged = table.Column<int>(type: "int", nullable: false),
                    WarningCount = table.Column<int>(type: "int", nullable: false),
                    WarningsJson = table.Column<string>(type: "longtext", nullable: false),
                    DryRunJson = table.Column<string>(type: "longtext", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_field_migration_runs", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_content_field_migration_runs_TenantId",
                table: "content_field_migration_runs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_field_migration_runs_TenantId_FieldKey",
                table: "content_field_migration_runs",
                columns: new[] { "TenantId", "FieldKey" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_field_migration_runs");
        }
    }
}
