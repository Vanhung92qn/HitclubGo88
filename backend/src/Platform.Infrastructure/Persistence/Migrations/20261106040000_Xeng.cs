using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xeng, the family's first version "Xeng Tai Xiu" (gid 404, docs/THIET-KE-XENG.md section 4.3): its rounds - their result
    /// written by the close alone - bets, gate totals and positions; the admin's pending results; the ledger's
    /// <c>xeng_round_escrow</c> kind (65); and the game's lease row and switch, inserted CLOSED.
    /// The SQL lives in Persistence/Sql/V250_xeng.sql.
    /// </summary>
    public partial class Xeng : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V250_xeng.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
