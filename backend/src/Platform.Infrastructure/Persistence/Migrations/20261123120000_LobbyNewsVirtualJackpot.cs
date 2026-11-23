using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Virtual jackpot news (News &amp; Mail lane, Phase 2c-A): lobby.news gains a source (admin / real jackpot / virtual jackpot) tied
    /// to auto_retract_at, a per-(game, pop) marker for the virtual jackpot news, and the admin preview list gains the source. The SQL
    /// lives in Persistence/Sql/V482_news_virtual_jackpot.sql.
    /// </summary>
    public partial class LobbyNewsVirtualJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V482_news_virtual_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
