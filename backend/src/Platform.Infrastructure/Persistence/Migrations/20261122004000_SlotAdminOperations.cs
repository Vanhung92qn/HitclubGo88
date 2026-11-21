using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's Slot section, part four (docs/THIET-KE-ADMIN-SLOT.md sections 5 and 7, step E): the jackpots, the operations and what an
    /// open cc30 session drew ahead, read by admin_board_reader. The SQL lives in Persistence/Sql/V474_slot_admin_operations.sql.
    /// </summary>
    public partial class SlotAdminOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V474_slot_admin_operations.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
