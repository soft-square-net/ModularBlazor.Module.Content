using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class CategoryTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TermId",
                table: "content_post_categories",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CategoryTermId",
                table: "content_contents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TermId",
                table: "content_categories",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_categories_TermId",
                table: "content_post_categories",
                column: "TermId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_CategoryTermId",
                table: "content_contents",
                column: "CategoryTermId");

            migrationBuilder.CreateIndex(
                name: "IX_content_categories_PressId_TermId",
                table: "content_categories",
                columns: new[] { "PressId", "TermId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_content_post_categories_TermId",
                table: "content_post_categories");

            migrationBuilder.DropIndex(
                name: "IX_content_contents_CategoryTermId",
                table: "content_contents");

            migrationBuilder.DropIndex(
                name: "IX_content_categories_PressId_TermId",
                table: "content_categories");

            migrationBuilder.DropColumn(
                name: "TermId",
                table: "content_post_categories");

            migrationBuilder.DropColumn(
                name: "CategoryTermId",
                table: "content_contents");

            migrationBuilder.DropColumn(
                name: "TermId",
                table: "content_categories");
        }
    }
}
