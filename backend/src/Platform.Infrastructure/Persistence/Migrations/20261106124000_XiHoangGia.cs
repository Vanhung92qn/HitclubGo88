using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xi Dach, the family's first version "Hoang Gia" (gid 422, docs/THIET-KE-XI-HOANG-GIA.md section 5): its public and solo tables,
    /// seats, the players' auto-draw setting, rounds, hands, bets and positions; the ledger's <c>xi_dach_round_escrow</c> kind (66);
    /// and the game's lease row and switch, inserted CLOSED. The SQL lives in Persistence/Sql/V260_xihoanggia.sql.
    /// </summary>
    public partial class XiHoangGia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V260_xihoanggia.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
