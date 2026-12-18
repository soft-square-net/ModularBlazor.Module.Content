using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class AuthorPosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AuthorsIndexed",
                schema: "content",
                table: "post_listings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "post_listing_authors",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    AuthorKey = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listing_authors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listing_authors_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_AuthorsIndexed",
                schema: "content",
                table: "post_listings",
                column: "AuthorsIndexed");

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_authors_AuthorKey",
                schema: "content",
                table: "post_listing_authors",
                column: "AuthorKey");

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_authors_PostId_AuthorKey",
                schema: "content",
                table: "post_listing_authors",
                columns: new[] { "PostId", "AuthorKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_authors_TenantId",
                schema: "content",
                table: "post_listing_authors",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_listing_authors",
                schema: "content");

            migrationBuilder.DropIndex(
                name: "IX_post_listings_AuthorsIndexed",
                schema: "content",
                table: "post_listings");

            migrationBuilder.DropColumn(
                name: "AuthorsIndexed",
                schema: "content",
                table: "post_listings");
        }
    }
}
