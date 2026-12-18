using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class AuthorProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_author_profiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Slug = table.Column<string>(type: "NVARCHAR2(80)", maxLength: 80, nullable: false),
                    UserId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    PhotoUrl = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    Published = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    TextsJson = table.Column<string>(type: "NCLOB", nullable: false),
                    LinksJson = table.Column<string>(type: "NCLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_author_profiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_author_profiles_TenantId",
                table: "content_author_profiles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_author_profiles_TenantId_Slug",
                table: "content_author_profiles",
                columns: new[] { "TenantId", "Slug" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_author_profiles");
        }
    }
}
