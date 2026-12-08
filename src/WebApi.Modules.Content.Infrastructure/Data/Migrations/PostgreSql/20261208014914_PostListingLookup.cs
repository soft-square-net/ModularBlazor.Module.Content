using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class PostListingLookup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Language",
                schema: "content",
                table: "post_listings",
                type: "character varying(35)",
                maxLength: 35,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_Language_SortAt",
                schema: "content",
                table: "post_listings",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_SortAt",
                schema: "content",
                table: "post_listings",
                column: "SortAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_post_listings_Language_SortAt",
                schema: "content",
                table: "post_listings");

            migrationBuilder.DropIndex(
                name: "IX_post_listings_SortAt",
                schema: "content",
                table: "post_listings");

            migrationBuilder.DropColumn(
                name: "Language",
                schema: "content",
                table: "post_listings");
        }
    }
}
