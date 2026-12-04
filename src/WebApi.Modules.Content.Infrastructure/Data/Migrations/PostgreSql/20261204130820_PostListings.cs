using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class PostListings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "post_listing_concepts",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    ConceptId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listing_concepts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listing_concepts_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_listing_languages",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    Language = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                    SortAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listing_languages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listing_languages_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_listings",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    SortAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConceptsIndexed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listings_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_concepts_ConceptId",
                schema: "content",
                table: "post_listing_concepts",
                column: "ConceptId");

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_concepts_PostId_ConceptId",
                schema: "content",
                table: "post_listing_concepts",
                columns: new[] { "PostId", "ConceptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_concepts_TenantId",
                schema: "content",
                table: "post_listing_concepts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_languages_Language_SortAt",
                schema: "content",
                table: "post_listing_languages",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_languages_PostId_Language",
                schema: "content",
                table: "post_listing_languages",
                columns: new[] { "PostId", "Language" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_languages_TenantId",
                schema: "content",
                table: "post_listing_languages",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_ConceptsIndexed",
                schema: "content",
                table: "post_listings",
                column: "ConceptsIndexed");

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_PostId",
                schema: "content",
                table: "post_listings",
                column: "PostId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_TenantId",
                schema: "content",
                table: "post_listings",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_listing_concepts",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_listing_languages",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_listings",
                schema: "content");
        }
    }
}
