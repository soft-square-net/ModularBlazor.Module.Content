using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class KindUrlPatterns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FirstPublishedAt",
                schema: "content",
                table: "articles",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublishedUrlPattern",
                schema: "content",
                table: "articles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduledUrlPattern",
                schema: "content",
                table: "articles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "post_kind_urls",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Pattern = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_kind_urls", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_post_kind_urls_TenantId",
                schema: "content",
                table: "post_kind_urls",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_kind_urls_TenantId_Kind",
                schema: "content",
                table: "post_kind_urls",
                columns: new[] { "TenantId", "Kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_kind_urls",
                schema: "content");

            migrationBuilder.DropColumn(
                name: "FirstPublishedAt",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "PublishedUrlPattern",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "ScheduledUrlPattern",
                schema: "content",
                table: "articles");
        }
    }
}
