using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá (gid 400, docs/THIET-KE-BAN-CA.md section 6): the rooms' bullet levels and return, the desks and their fish
    /// worlds' seeds, a player's sessions at a desk — one batch at a time, each bullet resolved once, each fish caught once —
    /// the ledger's <c>ban_ca_session_escrow</c> kind (72); the game inserted CLOSED and served by each player's session.
    /// The SQL lives in Persistence/Sql/V340_banca.sql.
    /// </summary>
    public partial class BanCa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V340_banca.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
