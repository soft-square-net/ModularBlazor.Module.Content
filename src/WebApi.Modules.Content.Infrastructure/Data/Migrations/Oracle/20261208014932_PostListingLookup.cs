using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class PostListingLookup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "content_post_listings",
                type: "NVARCHAR2(35)",
                maxLength: 35,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_Language_SortAt",
                table: "content_post_listings",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_SortAt",
                table: "content_post_listings",
                column: "SortAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_content_post_listings_Language_SortAt",
                table: "content_post_listings");

            migrationBuilder.DropIndex(
                name: "IX_content_post_listings_SortAt",
                table: "content_post_listings");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "content_post_listings");
        }
    }
}
