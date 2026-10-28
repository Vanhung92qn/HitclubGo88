using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rong Ho (Dragon Tiger), gid 507 (docs/THIET-KE-RONG-HO.md section 4): its rounds - inserted with their two cards,
    /// drawn at the open, and their slot gems - bets, gate totals and positions; the ledger's <c>rong_ho_round_escrow</c>
    /// kind (25); and the game's lease row and switch, inserted CLOSED. The SQL lives in Persistence/Sql/V100_rongho.sql.
    /// </summary>
    public partial class RongHo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V100_rongho.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
