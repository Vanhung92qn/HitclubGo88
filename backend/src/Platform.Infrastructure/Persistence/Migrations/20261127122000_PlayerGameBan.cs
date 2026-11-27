using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's player detail page, part B2 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4): a person banned from games — player_admin's
    /// identity.admin_ban_games and identity.admin_lift_game_bans. The SQL lives in Persistence/Sql/V542_player_game_ban.sql.
    /// </summary>
    public partial class PlayerGameBan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V542_player_game_ban.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
