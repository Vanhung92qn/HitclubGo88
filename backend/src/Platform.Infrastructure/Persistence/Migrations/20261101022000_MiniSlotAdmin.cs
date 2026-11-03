using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The mini slots' admin page (docs/THIET-KE-MINI-SLOT.md section 8): a game's auto-lose, an order for a player's next spin,
    /// and the board. The SQL lives in Persistence/Sql/V172_minislot_admin.sql.
    /// </summary>
    public partial class MiniSlotAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V172_minislot_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
