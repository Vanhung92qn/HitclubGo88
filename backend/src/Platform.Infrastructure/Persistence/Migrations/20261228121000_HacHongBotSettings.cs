using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hắc Hồng 610's guests (the lead's ticket 23 of 2026-12-27): a new version of the bot settings with game 610's row, every other game's
    /// copied as it stands. The SQL lives in Persistence/Sql/V921_hachong_bot_settings.sql.
    /// </summary>
    public partial class HacHongBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V921_hachong_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
