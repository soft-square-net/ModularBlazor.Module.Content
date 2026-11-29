using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class WorkflowRunsAndLocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProcessingMinutes",
                schema: "content",
                table: "presses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DueAt",
                schema: "content",
                table: "contents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LockExpiresAt",
                schema: "content",
                table: "contents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockRunId",
                schema: "content",
                table: "contents",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LockStamp",
                schema: "content",
                table: "contents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LockedAt",
                schema: "content",
                table: "contents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockedBy",
                schema: "content",
                table: "contents",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RunId",
                schema: "content",
                table: "articles",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RunKilledAt",
                schema: "content",
                table: "articles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RunProjectId",
                schema: "content",
                table: "articles",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "section_processing_times",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PressId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_section_processing_times", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_commands",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    CommandKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: true),
                    SentBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TaskId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_commands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_settings",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CommandsOnly = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_settings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_contents_LockedBy",
                schema: "content",
                table: "contents",
                column: "LockedBy");

            migrationBuilder.CreateIndex(
                name: "IX_contents_LockExpiresAt",
                schema: "content",
                table: "contents",
                column: "LockExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_contents_LockRunId",
                schema: "content",
                table: "contents",
                column: "LockRunId");

            migrationBuilder.CreateIndex(
                name: "IX_articles_RunId",
                schema: "content",
                table: "articles",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_section_processing_times_PressId_UnitId",
                schema: "content",
                table: "section_processing_times",
                columns: new[] { "PressId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_section_processing_times_TenantId",
                schema: "content",
                table: "section_processing_times",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_commands_PostId_CommandKey",
                schema: "content",
                table: "workflow_commands",
                columns: new[] { "PostId", "CommandKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_commands_TenantId",
                schema: "content",
                table: "workflow_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_settings_TenantId",
                schema: "content",
                table: "workflow_settings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "section_processing_times",
                schema: "content");

            migrationBuilder.DropTable(
                name: "workflow_commands",
                schema: "content");

            migrationBuilder.DropTable(
                name: "workflow_settings",
                schema: "content");

            migrationBuilder.DropIndex(
                name: "IX_contents_LockedBy",
                schema: "content",
                table: "contents");

            migrationBuilder.DropIndex(
                name: "IX_contents_LockExpiresAt",
                schema: "content",
                table: "contents");

            migrationBuilder.DropIndex(
                name: "IX_contents_LockRunId",
                schema: "content",
                table: "contents");

            migrationBuilder.DropIndex(
                name: "IX_articles_RunId",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "ProcessingMinutes",
                schema: "content",
                table: "presses");

            migrationBuilder.DropColumn(
                name: "DueAt",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "LockExpiresAt",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "LockRunId",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "LockStamp",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "LockedAt",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "LockedBy",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "RunId",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "RunKilledAt",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "RunProjectId",
                schema: "content",
                table: "articles");
        }
    }
}
