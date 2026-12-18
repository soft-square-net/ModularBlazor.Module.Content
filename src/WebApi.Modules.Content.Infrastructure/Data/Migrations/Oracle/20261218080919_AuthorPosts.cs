using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class AuthorPosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AuthorsIndexed",
                table: "content_post_listings",
                type: "BOOLEAN",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "content_post_listing_authors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    AuthorKey = table.Column<string>(type: "NVARCHAR2(90)", maxLength: 90, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listing_authors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listing_authors_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_AuthorsIndexed",
                table: "content_post_listings",
                column: "AuthorsIndexed");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_authors_AuthorKey",
                table: "content_post_listing_authors",
                column: "AuthorKey");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_authors_PostId_AuthorKey",
                table: "content_post_listing_authors",
                columns: new[] { "PostId", "AuthorKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_authors_TenantId",
                table: "content_post_listing_authors",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_listing_authors");

            migrationBuilder.DropIndex(
                name: "IX_content_post_listings_AuthorsIndexed",
                table: "content_post_listings");

            migrationBuilder.DropColumn(
                name: "AuthorsIndexed",
                table: "content_post_listings");
        }
    }
}
