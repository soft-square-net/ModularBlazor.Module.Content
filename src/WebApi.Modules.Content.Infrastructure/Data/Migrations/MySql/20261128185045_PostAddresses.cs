using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class PostAddresses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PublishedPinsJson",
                table: "content_articles",
                type: "longtext",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedUpdatedAt",
                table: "content_articles",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "content_post_addresses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Culture = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: false),
                    Prefix = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    IsLive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Since = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RetiredAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_addresses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_addresses_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_PublishedUrlPrefix",
                table: "content_articles",
                column: "PublishedUrlPrefix");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_addresses_PostId_Culture_Prefix_Slug",
                table: "content_post_addresses",
                columns: new[] { "PostId", "Culture", "Prefix", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_addresses_Slug_Prefix",
                table: "content_post_addresses",
                columns: new[] { "Slug", "Prefix" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_addresses");

            migrationBuilder.DropIndex(
                name: "IX_content_articles_PublishedUrlPrefix",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "PublishedPinsJson",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "PublishedUpdatedAt",
                table: "content_articles");
        }
    }
}
