using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The virtual jackpot history of the cc30 slots with a jackpot, on, and its switch for their admin page (docs/HOP-DONG-SLOT-CC30.md §13;
    /// the owner, 2026-12-26). The SQL lives in Persistence/Sql/V1129_cc30_slot_virtual_boards.sql.
    /// </summary>
    public partial class Cc30SlotVirtualBoards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1129_cc30_slot_virtual_boards.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
