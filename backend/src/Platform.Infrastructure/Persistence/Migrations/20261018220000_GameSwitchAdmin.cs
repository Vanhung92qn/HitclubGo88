using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P8 admin panel game open/close (Phase 3): grants backoffice_app the game.game_switch access it toggles games with
    /// (the same statement the worker uses) and read on game.lease / game.card_game for the openability signal. Grant-only.
    /// The SQL lives in Persistence/Sql/V036_game_switch_admin.sql (V035 is the lobby stream's).
    /// </summary>
    public partial class GameSwitchAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V036_game_switch_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
