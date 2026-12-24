using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class PostCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CorrectionAnswer",
                table: "content_articles",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CorrectionAskedAt",
                table: "content_articles",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CorrectionDeclinedAt",
                table: "content_articles",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrectionNote",
                table: "content_articles",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CorrectionAnswer",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "CorrectionAskedAt",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "CorrectionDeclinedAt",
                table: "content_articles");

            migrationBuilder.DropColumn(
                name: "CorrectionNote",
                table: "content_articles");
        }
    }
}
