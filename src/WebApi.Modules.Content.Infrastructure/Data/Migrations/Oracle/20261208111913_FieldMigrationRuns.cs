using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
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
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    FieldKey = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    ToVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    State = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: false),
                    StartedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Reason = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true),
                    Phase = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: false),
                    ContentsDone = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    LastPostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    ContentsScanned = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    ContentsChanged = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PostsScanned = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PostsChanged = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    WarningCount = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    WarningsJson = table.Column<string>(type: "NCLOB", nullable: false),
                    DryRunJson = table.Column<string>(type: "NCLOB", nullable: true),
                    Version = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_field_migration_runs", x => x.Id);
                });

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
