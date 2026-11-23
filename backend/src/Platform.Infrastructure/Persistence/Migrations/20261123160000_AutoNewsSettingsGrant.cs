using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The automatic-news settings' setter can read the row it updates (News &amp; Mail lane; V481's missing grant). The SQL lives in
    /// Persistence/Sql/V486_auto_news_settings_grant.sql.
    /// </summary>
    public partial class AutoNewsSettingsGrant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V486_auto_news_settings_grant.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
