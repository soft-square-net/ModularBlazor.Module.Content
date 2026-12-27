using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class PostPreviewLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PreviewExpiresAt",
                table: "content_articles",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewTokenHash",
                table: "content_articles",
                type: "NVARCHAR2(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_PreviewTokenHash",
                table: "content_articles",
                column: "PreviewTokenHash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_content_articles_PreviewTokenHash",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "PreviewExpiresAt",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "PreviewTokenHash",
                table: "content_articles");
        }
    }
}
