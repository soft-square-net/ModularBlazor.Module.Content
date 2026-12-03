using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class CategoriesPerPress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_content_categories",
                table: "content_categories");

            migrationBuilder.DropIndex(
                name: "IX_content_categories_PressId",
                table: "content_categories");

            migrationBuilder.AddPrimaryKey(
                name: "PK_content_categories",
                table: "content_categories",
                columns: new[] { "PressId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_content_categories_Id",
                table: "content_categories",
                column: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_content_categories",
                table: "content_categories");

            migrationBuilder.DropIndex(
                name: "IX_content_categories_Id",
                table: "content_categories");

            migrationBuilder.AddPrimaryKey(
                name: "PK_content_categories",
                table: "content_categories",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_content_categories_PressId",
                table: "content_categories",
                column: "PressId");
        }
    }
}
