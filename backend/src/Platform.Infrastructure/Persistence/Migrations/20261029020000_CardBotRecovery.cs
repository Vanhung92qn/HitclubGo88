using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card-game bots' recovery: the deal levers' journal names a third lever and its two goals — CHECKs of a small
    /// table replaced; no lock a running round holds. The SQL lives in Persistence/Sql/V096_card_bot_recovery.sql
    /// (docs/THIET-KE-BOT-GAME-BAI.md §12).
    /// </summary>
    public partial class CardBotRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V096_card_bot_recovery.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
