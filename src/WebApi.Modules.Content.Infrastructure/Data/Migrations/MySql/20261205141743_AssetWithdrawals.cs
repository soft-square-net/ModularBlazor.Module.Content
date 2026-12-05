using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Migrations.MySql
{
    /// <inheritdoc />
    public partial class AssetWithdrawals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_asset_withdrawals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<Guid>(type: "char(36)", nullable: false),
                    FileVersion = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    WithdrawnBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    WithdrawnAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    State = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    OwnerId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: true),
                    UnitPath = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true),
                    OriginalsJson = table.Column<string>(type: "longtext", nullable: false),
                    ReinstatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ClosedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_asset_withdrawals", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_content_asset_withdrawals_ItemId",
                table: "content_asset_withdrawals",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_content_asset_withdrawals_PostId",
                table: "content_asset_withdrawals",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_content_asset_withdrawals_TenantId",
                table: "content_asset_withdrawals",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_asset_withdrawals");
        }
    }
}
