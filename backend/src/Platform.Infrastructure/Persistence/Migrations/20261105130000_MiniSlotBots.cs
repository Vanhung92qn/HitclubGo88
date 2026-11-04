using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The mini slots' bots (docs/THIET-KE-MINI-SLOT.md section 12): a game's switch for its bots, its setter, and the board
    /// telling the bots' spins apart. The SQL lives in Persistence/Sql/V173_minislot_bots.sql.
    /// </summary>
    public partial class MiniSlotBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V173_minislot_bots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
