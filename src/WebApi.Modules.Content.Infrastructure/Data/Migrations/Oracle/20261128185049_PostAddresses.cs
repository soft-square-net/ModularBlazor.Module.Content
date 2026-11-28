using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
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
                type: "NCLOB",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PublishedUpdatedAt",
                table: "content_articles",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "content_post_addresses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Culture = table.Column<string>(type: "NVARCHAR2(35)", maxLength: 35, nullable: false),
                    Prefix = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    IsLive = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    RetiredAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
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
                });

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
