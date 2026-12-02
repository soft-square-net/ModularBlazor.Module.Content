using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class BodyTree : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "InTray",
                schema: "content",
                table: "post_contents",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ParentId",
                schema: "content",
                table: "post_contents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "post_body_backups",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    PostVersion = table.Column<int>(type: "int", nullable: false),
                    ContentsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DocumentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PublishedDocumentJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PublishedBody = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TranslationsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PublishedTranslationsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MigratedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevertedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_body_backups", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_post_body_backups_TenantId",
                schema: "content",
                table: "post_body_backups",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_body_backups_TenantId_PostId",
                schema: "content",
                table: "post_body_backups",
                columns: new[] { "TenantId", "PostId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_body_backups",
                schema: "content");

            migrationBuilder.DropColumn(
                name: "InTray",
                schema: "content",
                table: "post_contents");

            migrationBuilder.DropColumn(
                name: "ParentId",
                schema: "content",
                table: "post_contents");
        }
    }
}
