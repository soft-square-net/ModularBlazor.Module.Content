using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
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
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    ConceptId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false)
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
                });

            migrationBuilder.CreateTable(
                name: "content_post_listing_languages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Language = table.Column<string>(type: "NVARCHAR2(35)", maxLength: 35, nullable: false),
                    SortAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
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
                });

            migrationBuilder.CreateTable(
                name: "content_post_listings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    SortAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    ConceptsIndexed = table.Column<bool>(type: "BOOLEAN", nullable: false)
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
                });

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
