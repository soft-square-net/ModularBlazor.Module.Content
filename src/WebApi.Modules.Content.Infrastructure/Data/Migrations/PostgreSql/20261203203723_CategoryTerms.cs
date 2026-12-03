using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class CategoryTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TermId",
                schema: "content",
                table: "post_categories",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CategoryTermId",
                schema: "content",
                table: "contents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TermId",
                schema: "content",
                table: "categories",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_categories_TermId",
                schema: "content",
                table: "post_categories",
                column: "TermId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_CategoryTermId",
                schema: "content",
                table: "contents",
                column: "CategoryTermId");

            migrationBuilder.CreateIndex(
                name: "IX_categories_PressId_TermId",
                schema: "content",
                table: "categories",
                columns: new[] { "PressId", "TermId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_post_categories_TermId",
                schema: "content",
                table: "post_categories");

            migrationBuilder.DropIndex(
                name: "IX_contents_CategoryTermId",
                schema: "content",
                table: "contents");

            migrationBuilder.DropIndex(
                name: "IX_categories_PressId_TermId",
                schema: "content",
                table: "categories");

            migrationBuilder.DropColumn(
                name: "TermId",
                schema: "content",
                table: "post_categories");

            migrationBuilder.DropColumn(
                name: "CategoryTermId",
                schema: "content",
                table: "contents");

            migrationBuilder.DropColumn(
                name: "TermId",
                schema: "content",
                table: "categories");
        }
    }
}
