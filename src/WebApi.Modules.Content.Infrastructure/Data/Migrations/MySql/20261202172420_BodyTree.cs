using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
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
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ParentId",
                table: "content_post_contents",
                type: "char(36)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "content_post_body_backups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    PostVersion = table.Column<int>(type: "int", nullable: false),
                    ContentsJson = table.Column<string>(type: "longtext", nullable: false),
                    DocumentJson = table.Column<string>(type: "longtext", nullable: false),
                    PublishedDocumentJson = table.Column<string>(type: "longtext", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "longtext", nullable: true),
                    Body = table.Column<string>(type: "longtext", nullable: true),
                    PublishedBody = table.Column<string>(type: "longtext", nullable: true),
                    TranslationsJson = table.Column<string>(type: "longtext", nullable: false),
                    PublishedTranslationsJson = table.Column<string>(type: "longtext", nullable: true),
                    CreatedJson = table.Column<string>(type: "longtext", nullable: false),
                    MigratedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RevertedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_body_backups", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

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
