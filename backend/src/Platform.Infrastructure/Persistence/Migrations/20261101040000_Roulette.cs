using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Roulette, the family's first version 3D (gid 427, docs/THIET-KE-ROULETTE.md section 4.3): its rounds - their result written
    /// by the close alone - bets, cancels, gate totals and positions; the admin's pending results; the ledger's
    /// <c>roulette_round_escrow</c> kind (60); and the game's lease row and switch, inserted CLOSED.
    /// The SQL lives in Persistence/Sql/V190_roulette.sql.
    /// </summary>
    public partial class Roulette : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V190_roulette.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
