using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// What a tap on a lobby banner does on the generation-B wire (ticket 01 of batch 4, work 3): game.lobby_banner.tap and tap_arg, their
    /// CHECK, the admin's write of them and the page's list with them in it. The SQL lives in Persistence/Sql/V831_lobby_banner_tap.sql.
    /// </summary>
    public partial class LobbyBannerTap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V831_lobby_banner_tap.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
