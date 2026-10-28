using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card-game bots: how many players a game's table list shows besides those seated — one column with its CHECK, and
    /// a grant; no lock a running round holds. The SQL lives in Persistence/Sql/V095_card_bot_list_peak.sql
    /// (docs/THIET-KE-BOT-GAME-BAI.md §4.6).
    /// </summary>
    public partial class CardBotListPeak : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V095_card_bot_list_peak.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
