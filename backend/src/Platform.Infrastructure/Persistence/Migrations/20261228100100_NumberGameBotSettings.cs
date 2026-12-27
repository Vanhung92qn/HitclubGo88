using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Number Game 609's guests (ticket 21 of round 4): a new version of the bot settings with game 609's row — guests shown placing
    /// tickets on the page's board and talking in its chat —, every other game's as it stands. The SQL lives in
    /// Persistence/Sql/V901_number_game_bot_settings.sql.
    /// </summary>
    public partial class NumberGameBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V901_number_game_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
