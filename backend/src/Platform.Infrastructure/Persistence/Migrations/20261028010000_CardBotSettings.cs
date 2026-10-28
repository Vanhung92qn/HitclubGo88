using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card-game bots (P8, LAB): the admin's settings for the wallet bots at the card tables, one row per card game —
    /// a new table, its rows and grants, no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V094_card_bot_settings.sql (docs/THIET-KE-BOT-GAME-BAI.md).
    /// </summary>
    public partial class CardBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V094_card_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
