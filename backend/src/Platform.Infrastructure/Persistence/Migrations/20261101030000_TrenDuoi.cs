using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Trên Dưới (gid 206, docs/THIET-KE-TREN-DUOI.md section 4): its sessions, each with its next card and deadline in the row;
    /// their steps; the five jackpots' settings; the ledger's <c>tren_duoi_session_escrow</c> kind (29); and the game's switch,
    /// inserted CLOSED. The SQL lives in Persistence/Sql/V180_trenduoi.sql.
    /// </summary>
    public partial class TrenDuoi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V180_trenduoi.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
