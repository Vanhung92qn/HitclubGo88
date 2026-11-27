using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby's banners managed at the admin panel (Banner &amp; CSKH, News &amp; Mail lane): game.lobby_banner (the picture in the row,
    /// its sha256 computed by the database), the admin's SECURITY DEFINER writes (news_mail_writer) and reads (admin_board_reader). The SQL
    /// lives in Persistence/Sql/V530_lobby_banner.sql.
    /// </summary>
    public partial class LobbyBanner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V530_lobby_banner.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
