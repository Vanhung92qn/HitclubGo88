using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby's event popup (ticket 01 of batch 4, work 5): a picture the admin uploads to the quest popup's "Sự kiện" tab, in
    /// game.lobby_banner beside the banner strip's own, told apart by its spot. The SQL lives in
    /// Persistence/Sql/V834_lobby_event_popup.sql.
    /// </summary>
    public partial class LobbyEventPopup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V834_lobby_event_popup.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
