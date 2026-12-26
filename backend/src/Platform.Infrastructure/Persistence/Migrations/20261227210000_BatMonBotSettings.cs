using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bát Môn 601's guests (the owner, 2026-12-26): a new version of the bot settings with game 601's row, and games 404, 415 and 501 — not
    /// hosted here — with no seat and no guest. The SQL lives in Persistence/Sql/V985_batmon_bot_settings.sql.
    /// </summary>
    public partial class BatMonBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V985_batmon_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
