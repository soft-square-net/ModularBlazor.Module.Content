using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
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
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CorrectionAskedAt",
                table: "content_articles",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CorrectionDeclinedAt",
                table: "content_articles",
                type: "TIMESTAMP(7) WITH TIME ZONE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrectionNote",
                table: "content_articles",
                type: "NVARCHAR2(500)",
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
