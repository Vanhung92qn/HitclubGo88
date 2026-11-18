using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Roulette C5's bots (gid 435): a new version of the bot settings with game 435's row, every game of the newest version kept
    /// (docs/THIET-KE-QUAN-LY-BOT.md section 16). The SQL lives in Persistence/Sql/V455_roulette_live_bot_settings.sql.
    /// </summary>
    public partial class RouletteLiveBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V455_roulette_live_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
