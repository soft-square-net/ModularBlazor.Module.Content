using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class PostListings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_post_listing_concepts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    ConceptId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listing_concepts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listing_concepts_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_listing_languages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Language = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: false),
                    SortAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listing_languages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listing_languages_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_listings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    SortAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ConceptsIndexed = table.Column<bool>(type: "tinyint(1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listings_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_concepts_ConceptId",
                table: "content_post_listing_concepts",
                column: "ConceptId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_concepts_PostId_ConceptId",
                table: "content_post_listing_concepts",
                columns: new[] { "PostId", "ConceptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_concepts_TenantId",
                table: "content_post_listing_concepts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_languages_Language_SortAt",
                table: "content_post_listing_languages",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_languages_PostId_Language",
                table: "content_post_listing_languages",
                columns: new[] { "PostId", "Language" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_languages_TenantId",
                table: "content_post_listing_languages",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_ConceptsIndexed",
                table: "content_post_listings",
                column: "ConceptsIndexed");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_PostId",
                table: "content_post_listings",
                column: "PostId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_TenantId",
                table: "content_post_listings",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_listing_concepts");

            migrationBuilder.DropTable(
                name: "content_post_listing_languages");

            migrationBuilder.DropTable(
                name: "content_post_listings");
        }
    }
}
