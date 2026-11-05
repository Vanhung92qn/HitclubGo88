using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Keno, the family's first version (gid 415, docs/THIET-KE-KENO.md section 4.3): its rounds - their ten balls written by the close
    /// alone - side bets, tickets, gate totals and positions; the players' saved sets of numbers; the admin's pending results; the ledger's
    /// <c>keno_round_escrow</c> kind (64); and the game's lease row and switch, inserted CLOSED.
    /// The SQL lives in Persistence/Sql/V240_keno.sql.
    /// </summary>
    public partial class Keno : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V240_keno.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
