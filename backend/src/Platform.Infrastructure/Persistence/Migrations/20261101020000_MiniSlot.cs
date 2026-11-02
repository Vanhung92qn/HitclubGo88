using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The mini slot family (docs/THIET-KE-MINI-SLOT.md section 5): its jackpots, its spins, an operator's levers, the ledger's
    /// <c>slot_jackpot</c> kind (28), and the switches of its three games, inserted CLOSED. The SQL lives in
    /// Persistence/Sql/V170_minislot.sql.
    /// </summary>
    public partial class MiniSlot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V170_minislot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: spins hold money's history.");
        }
    }
}
