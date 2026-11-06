using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family ("mitek", docs/THIET-KE-SLOT-CC30.md section 6): play sessions and their steps - a step written
    /// once, its session moved one version a step - the jackpots of each game, bet level and tier, an operator's levers, the
    /// ledger's <c>cc30_slot_jackpot</c> kind (67); Na Tra (gid 421) inserted CLOSED and served by each player's session.
    /// The SQL lives in Persistence/Sql/V280_cc30slot.sql.
    /// </summary>
    public partial class Cc30Slot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V280_cc30slot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
