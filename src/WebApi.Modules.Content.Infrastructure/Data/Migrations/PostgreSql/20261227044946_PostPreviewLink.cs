using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class PostPreviewLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PreviewExpiresAt",
                schema: "content",
                table: "articles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewTokenHash",
                schema: "content",
                table: "articles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_articles_PreviewTokenHash",
                schema: "content",
                table: "articles",
                column: "PreviewTokenHash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_articles_PreviewTokenHash",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "PreviewExpiresAt",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "PreviewTokenHash",
                schema: "content",
                table: "articles");
        }
    }
}
