using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Blackjack (gid 13, docs/THIET-KE-BLACKJACK.md section 5): its rooms, seats, rounds, hands, pair bets and what is told at each
    /// room; the ledger's <c>blackjack_round_escrow</c> kind (27); and the game's lease row and switch, inserted CLOSED. The SQL lives
    /// in Persistence/Sql/V160_blackjack.sql.
    /// </summary>
    public partial class Blackjack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V160_blackjack.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
