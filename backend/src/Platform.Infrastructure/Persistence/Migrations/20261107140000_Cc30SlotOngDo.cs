using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Ông Đồ (gid 418), the cc30 slot family's second version (docs/THIET-KE-SLOT-CC30.md section 16): its 16 jackpots and its
    /// switch CLOSED, served by each player's session; what a player carries of each bet level from one session to the next
    /// (<c>game.cc30_slot_carry</c>); a session of extra level 0; and an operator's order that leaves waiting once, its content
    /// fixed as it does (OD9). The SQL lives in Persistence/Sql/V283_cc30slot_ongdo.sql.
    /// </summary>
    public partial class Cc30SlotOngDo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V283_cc30slot_ongdo.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
