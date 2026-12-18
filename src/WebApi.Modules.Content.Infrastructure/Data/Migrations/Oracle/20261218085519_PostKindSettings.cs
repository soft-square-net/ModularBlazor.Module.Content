using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class PostKindSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_post_kind_settings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    ListPage = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    UrlPrefix = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    NamesJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: false),
                    PressIdsJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Version = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_kind_settings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_kind_settings_TenantId",
                table: "content_post_kind_settings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_kind_settings_TenantId_Kind",
                table: "content_post_kind_settings",
                columns: new[] { "TenantId", "Kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_post_kind_settings");
        }
    }
}
