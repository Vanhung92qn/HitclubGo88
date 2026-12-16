using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sixteen slot games leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2C): the ten cc30 slots and Sunwin's six Simms
    /// slots lose their switches, the rows that point at them, and their lease rows; refused while an X2 gamble of theirs still plays.
    /// The SQL lives in Persistence/Sql/V732_remove_slot_games.sql.
    /// </summary>
    public partial class RemoveSlotGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V732_remove_slot_games.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
