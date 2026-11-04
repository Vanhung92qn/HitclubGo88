using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Poker's row of bot settings, off, with the chips its bots buy. The SQL lives in Persistence/Sql/V111_poker_bots.sql
    /// (docs/THIET-KE-BOT-GAME-BAI.md §5.6).
    /// </summary>
    public partial class PokerBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V111_poker_bots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
