using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Poker on the cc30 tables, the family's version "AOF" - All-in or Fold (gid 426, docs/THIET-KE-POKER-AOF.md section 5): its levels,
    /// tables, sittings, hands, the seats of a hand and the moves the clients sent; the ledger's <c>poker_seat_stack</c> kind (69); and
    /// the game's lease row and switch, inserted CLOSED. The SQL lives in Persistence/Sql/V310_pokeraof.sql.
    /// </summary>
    public partial class PokerAof : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V310_pokeraof.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: hands hold money's history.");
        }
    }
}
