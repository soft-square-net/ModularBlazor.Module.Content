using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class PostKindSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "post_kind_settings",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ListPage = table.Column<bool>(type: "boolean", nullable: false),
                    UrlPrefix = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    NamesJson = table.Column<string>(type: "text", nullable: false),
                    PressIdsJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_kind_settings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_post_kind_settings_TenantId",
                schema: "content",
                table: "post_kind_settings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_kind_settings_TenantId_Kind",
                schema: "content",
                table: "post_kind_settings",
                columns: new[] { "TenantId", "Kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "post_kind_settings",
                schema: "content");
        }
    }
}
