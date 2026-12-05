using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class PostRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PublishedRevision",
                table: "content_articles",
                type: "NUMBER(10)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "content_articles",
                type: "NUMBER(10)",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "RevisionKey",
                table: "content_articles",
                type: "NVARCHAR2(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "content_post_revisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Revision = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Kind = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: false),
                    By = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    State = table.Column<string>(type: "NVARCHAR2(32)", maxLength: 32, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Title = table.Column<string>(type: "NVARCHAR2(300)", maxLength: 300, nullable: false),
                    SchemaId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    SchemaVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    DocumentJson = table.Column<string>(type: "NCLOB", nullable: false),
                    ContentsJson = table.Column<string>(type: "NCLOB", nullable: true),
                    PinsJson = table.Column<string>(type: "NCLOB", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_revisions_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_revisions_PostId_Revision",
                table: "content_post_revisions",
                columns: new[] { "PostId", "Revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_revisions");

            migrationBuilder.DropColumn(
                name: "PublishedRevision",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "RevisionKey",
                table: "content_articles");
        }
    }
}
