using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Đào Vàng (canonical 607, the Hitclub and Go88 clients' vgmn_230; docs/cong/go88/HOP-DONG-DAO-VANG.md): one player's
    /// sessions on a board of twenty rocks, each with its bombs and its deadline in the row; the ledger's
    /// <c>dao_vang_session_escrow</c> kind (79); and the game's switch, inserted CLOSED. The SQL lives in
    /// Persistence/Sql/V880_daovang.sql.
    /// </summary>
    public partial class DaoVang : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V880_daovang.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
