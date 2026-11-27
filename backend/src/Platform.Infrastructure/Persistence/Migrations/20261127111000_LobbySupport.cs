using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby's customer-care links (Banner &amp; CSKH, News &amp; Mail lane): game.lobby_support (one row), the admin's SECURITY DEFINER
    /// write (news_mail_writer) and read (admin_board_reader). The SQL lives in Persistence/Sql/V531_lobby_support.sql.
    /// </summary>
    public partial class LobbySupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V531_lobby_support.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
