using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family on the mini slots' admin page (docs/THIET-KE-SLOT-CC30.md section 9): a game's auto-lose and an order for a
    /// player's next paid spin (result_setter's), and a game's board (admin_board_reader's), for backoffice_app alone. The SQL lives in
    /// Persistence/Sql/V282_cc30slot_admin.sql.
    /// </summary>
    public partial class Cc30SlotAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V282_cc30slot_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
