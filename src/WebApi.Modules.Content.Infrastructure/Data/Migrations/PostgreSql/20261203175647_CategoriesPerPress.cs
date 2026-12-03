using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class CategoriesPerPress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_categories",
                schema: "content",
                table: "categories");

            migrationBuilder.DropIndex(
                name: "IX_categories_PressId",
                schema: "content",
                table: "categories");

            migrationBuilder.AddPrimaryKey(
                name: "PK_categories",
                schema: "content",
                table: "categories",
                columns: new[] { "PressId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_categories_Id",
                schema: "content",
                table: "categories",
                column: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_categories",
                schema: "content",
                table: "categories");

            migrationBuilder.DropIndex(
                name: "IX_categories_Id",
                schema: "content",
                table: "categories");

            migrationBuilder.AddPrimaryKey(
                name: "PK_categories",
                schema: "content",
                table: "categories",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_categories_PressId",
                schema: "content",
                table: "categories",
                column: "PressId");
        }
    }
}
