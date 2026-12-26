using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby's season and the links of its support menu, set at the admin panel: game.lobby_look (one row), the admin's SECURITY DEFINER
    /// writes (news_mail_writer) and read (admin_board_reader). The SQL lives in Persistence/Sql/V830_lobby_look.sql.
    /// </summary>
    public partial class LobbyLook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V830_lobby_look.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
