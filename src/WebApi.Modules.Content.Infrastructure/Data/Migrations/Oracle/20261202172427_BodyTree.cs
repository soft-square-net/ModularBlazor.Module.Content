using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class BodyTree : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "InTray",
                table: "content_post_contents",
                type: "BOOLEAN",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ParentId",
                table: "content_post_contents",
                type: "RAW(16)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "content_post_body_backups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PostVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    ContentsJson = table.Column<string>(type: "NCLOB", nullable: false),
                    DocumentJson = table.Column<string>(type: "NCLOB", nullable: false),
                    PublishedDocumentJson = table.Column<string>(type: "NCLOB", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "NCLOB", nullable: true),
                    Body = table.Column<string>(type: "NCLOB", nullable: true),
                    PublishedBody = table.Column<string>(type: "NCLOB", nullable: true),
                    TranslationsJson = table.Column<string>(type: "NCLOB", nullable: false),
                    PublishedTranslationsJson = table.Column<string>(type: "NCLOB", nullable: true),
                    CreatedJson = table.Column<string>(type: "NCLOB", nullable: false),
                    MigratedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    RevertedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_body_backups", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_body_backups_TenantId",
                table: "content_post_body_backups",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_body_backups_TenantId_PostId",
                table: "content_post_body_backups",
                columns: new[] { "TenantId", "PostId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_body_backups");

            migrationBuilder.DropColumn(
                name: "InTray",
                table: "content_post_contents");

            migrationBuilder.DropColumn(
                name: "ParentId",
                table: "content_post_contents");
        }
    }
}
