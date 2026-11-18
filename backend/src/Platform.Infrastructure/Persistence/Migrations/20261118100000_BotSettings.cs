using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bot settings, versioned (docs/THIET-KE-QUAN-LY-BOT.md section 4): game.bot_settings_version, game.bot_game_settings, game.bot_settings_cancel,
    /// game.bot_settings_host, their assert-only triggers and grants. The SQL lives in Persistence/Sql/V440_bot_settings.sql.
    /// </summary>
    public partial class BotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V440_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
