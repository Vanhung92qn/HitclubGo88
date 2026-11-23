using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Automatic lobby news (News &amp; Mail lane, Phase 2b/2c/2d): the posting order's attempt counter, lobby.news' auto_retract_at
    /// and the admin-first shown-news selection, the jackpot-news and golden-board markers, and the automatic-news settings. The SQL
    /// lives in Persistence/Sql/V481_news_auto.sql.
    /// </summary>
    public partial class LobbyNewsAuto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V481_news_auto.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
