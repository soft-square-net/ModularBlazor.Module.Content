using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class WorkflowRunsAndLocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProcessingMinutes",
                table: "content_presses",
                type: "NUMBER(10)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DueAt",
                table: "content_contents",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LockExpiresAt",
                table: "content_contents",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockRunId",
                table: "content_contents",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LockStamp",
                table: "content_contents",
                type: "NUMBER(10)",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LockedAt",
                table: "content_contents",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockedBy",
                table: "content_contents",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RunId",
                table: "content_articles",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RunKilledAt",
                table: "content_articles",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RunProjectId",
                table: "content_articles",
                type: "RAW(16)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "content_section_processing_times",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PressId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    UnitId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    Minutes = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_section_processing_times", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "content_workflow_commands",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    CommandKey = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    RequestHash = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "NVARCHAR2(32)", maxLength: 32, nullable: false),
                    ContentId = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    SentBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    TaskId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_workflow_commands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "content_workflow_settings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    CommandsOnly = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    UpdatedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Version = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_workflow_settings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_LockedBy",
                table: "content_contents",
                column: "LockedBy");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_LockExpiresAt",
                table: "content_contents",
                column: "LockExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_LockRunId",
                table: "content_contents",
                column: "LockRunId");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_RunId",
                table: "content_articles",
                column: "RunId",
                unique: true,
                filter: "\"RunId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_content_section_processing_times_PressId_UnitId",
                table: "content_section_processing_times",
                columns: new[] { "PressId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_section_processing_times_TenantId",
                table: "content_section_processing_times",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_workflow_commands_PostId_CommandKey",
                table: "content_workflow_commands",
                columns: new[] { "PostId", "CommandKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_workflow_commands_TenantId",
                table: "content_workflow_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_workflow_settings_TenantId",
                table: "content_workflow_settings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_section_processing_times");

            migrationBuilder.DropTable(
                name: "content_workflow_commands");

            migrationBuilder.DropTable(
                name: "content_workflow_settings");

            migrationBuilder.DropIndex(
                name: "IX_content_contents_LockedBy",
                table: "content_contents");

            migrationBuilder.DropIndex(
                name: "IX_content_contents_LockExpiresAt",
                table: "content_contents");

            migrationBuilder.DropIndex(
                name: "IX_content_contents_LockRunId",
                table: "content_contents");

            migrationBuilder.DropIndex(
                name: "IX_content_articles_RunId",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "ProcessingMinutes",
                table: "content_presses");

            migrationBuilder.DropColumn(
                name: "DueAt",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "LockExpiresAt",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "LockRunId",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "LockStamp",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "LockedAt",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "LockedBy",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "RunId",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "RunKilledAt",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "RunProjectId",
                table: "content_articles");
        }
    }
}
