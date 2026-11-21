using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's Slot section, part three (docs/THIET-KE-ADMIN-SLOT.md section 5, step D): statistics over any span and the players, read
    /// by admin_board_reader. The SQL lives in Persistence/Sql/V473_slot_admin_stats.sql.
    /// </summary>
    public partial class SlotAdminStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V473_slot_admin_stats.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
