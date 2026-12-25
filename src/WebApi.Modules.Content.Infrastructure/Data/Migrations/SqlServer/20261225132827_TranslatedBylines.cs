using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.SqlServer
{
    /// <summary>The bylines of translated posts are read again: the lists now hold the translated names too.</summary>
    public partial class TranslatedBylines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE [content].[post_listings] SET [AuthorsIndexed] = 0 WHERE [PostId] IN (SELECT [Id] FROM [content].[articles] WHERE [PublishedTranslationsJson] IS NOT NULL)
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
