using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Baccarat, the family's first version Kim Tai (gid 420, docs/THIET-KE-BACCARAT.md section 4.3): its rounds - inserted
    /// with their coup, key and MD5, the coup steered only by the close - bets, gate totals and positions; the admin's pending
    /// results; the ledger's <c>baccarat_round_escrow</c> kind (24); and the game's lease row and switch, inserted CLOSED.
    /// The SQL lives in Persistence/Sql/V150_baccarat.sql.
    /// </summary>
    public partial class Baccarat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V150_baccarat.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
