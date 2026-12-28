using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class PostComments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_post_comments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    NodeId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    ParentId = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    Author = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Text = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    ResolvedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_comments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_comments_PostId",
                table: "content_post_comments",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_comments_TenantId",
                table: "content_post_comments",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_comments");
        }
    }
}
