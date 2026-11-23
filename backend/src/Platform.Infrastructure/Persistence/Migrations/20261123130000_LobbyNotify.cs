using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby ticker's lines written by the admin (News &amp; Mail lane, "Notify"): game.lobby_notify_line, the admin's SECURITY
    /// DEFINER writes (news_mail_writer) and read (admin_board_reader). The SQL lives in Persistence/Sql/V483_lobby_notify.sql.
    /// </summary>
    public partial class LobbyNotify : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V483_lobby_notify.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
