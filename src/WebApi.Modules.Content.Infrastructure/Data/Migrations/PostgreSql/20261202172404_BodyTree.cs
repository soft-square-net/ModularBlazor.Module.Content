using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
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
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ParentId",
                schema: "content",
                table: "post_contents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "post_body_backups",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    PostVersion = table.Column<int>(type: "integer", nullable: false),
                    ContentsJson = table.Column<string>(type: "text", nullable: false),
                    DocumentJson = table.Column<string>(type: "text", nullable: false),
                    PublishedDocumentJson = table.Column<string>(type: "text", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "text", nullable: true),
                    Body = table.Column<string>(type: "text", nullable: true),
                    PublishedBody = table.Column<string>(type: "text", nullable: true),
                    TranslationsJson = table.Column<string>(type: "text", nullable: false),
                    PublishedTranslationsJson = table.Column<string>(type: "text", nullable: true),
                    CreatedJson = table.Column<string>(type: "text", nullable: false),
                    MigratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevertedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
