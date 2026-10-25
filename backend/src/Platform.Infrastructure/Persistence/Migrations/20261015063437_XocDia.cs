using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa Tứ Linh, gid 14 (docs/THIET-KE-XOC-DIA.md §4.3): its rounds — inserted with their four-coin result and the
    /// MD5 of it — bets, gate totals and positions; the ledger's <c>xoc_dia_round_escrow</c> kind; and the game's lease row
    /// and switch, inserted CLOSED. The SQL lives in Persistence/Sql/V023_xocdia.sql.
    /// </summary>
    public partial class XocDia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V023_xocdia.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
