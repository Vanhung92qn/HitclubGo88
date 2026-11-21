using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's Slot section, part two (docs/THIET-KE-ADMIN-SLOT.md section 5, step C): the history of spins and sessions and one replayed, for the
    /// seventeen slot games, read by admin_board_reader. The SQL lives in Persistence/Sql/V471_slot_admin_history.sql.
    /// </summary>
    public partial class SlotAdminHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V471_slot_admin_history.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
