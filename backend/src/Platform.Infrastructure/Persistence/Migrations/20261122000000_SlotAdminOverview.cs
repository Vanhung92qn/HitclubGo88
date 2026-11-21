using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's Slot section, part one (docs/THIET-KE-ADMIN-SLOT.md section 5, step B): the overview and who is playing now in the
    /// seventeen slot games, read by admin_board_reader. The SQL lives in Persistence/Sql/V470_slot_admin_overview.sql.
    /// </summary>
    public partial class SlotAdminOverview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V470_slot_admin_overview.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
