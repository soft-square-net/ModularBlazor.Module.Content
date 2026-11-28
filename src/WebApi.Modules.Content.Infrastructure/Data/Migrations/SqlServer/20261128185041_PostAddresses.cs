using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class PostAddresses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PublishedPinsJson",
                schema: "content",
                table: "articles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PublishedUpdatedAt",
                schema: "content",
                table: "articles",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "post_addresses",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Culture = table.Column<string>(type: "nvarchar(35)", maxLength: 35, nullable: false),
                    Prefix = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsLive = table.Column<bool>(type: "bit", nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RetiredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_addresses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_addresses_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_articles_PublishedUrlPrefix",
                schema: "content",
                table: "articles",
                column: "PublishedUrlPrefix");

            migrationBuilder.CreateIndex(
                name: "IX_post_addresses_PostId_Culture_Prefix_Slug",
                schema: "content",
                table: "post_addresses",
                columns: new[] { "PostId", "Culture", "Prefix", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_addresses_Slug_Prefix",
                schema: "content",
                table: "post_addresses",
                columns: new[] { "Slug", "Prefix" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_addresses",
                schema: "content");

            migrationBuilder.DropIndex(
                name: "IX_articles_PublishedUrlPrefix",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "PublishedPinsJson",
                schema: "content",
                table: "articles");

            migrationBuilder.DropColumn(
                name: "PublishedUpdatedAt",
                schema: "content",
                table: "articles");
        }
    }
}
