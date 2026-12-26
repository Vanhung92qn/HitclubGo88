using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Siêu Tốc MD5 2303's virtual table (the lead's ticket of 2026-12-27): a new version of the bot settings with game 2303's row — guests who
    /// talk in its chat —, every other game's as it stands. The SQL lives in Persistence/Sql/V845_lode_md5_bot_settings.sql.
    /// </summary>
    public partial class LoDeMd5BotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V845_lode_md5_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
