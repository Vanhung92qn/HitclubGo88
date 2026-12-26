using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Aviator Classic 2506's virtual table (the owner's of 2026-12-26): a new version of the bot settings with game 2506's row, and games
    /// 303, 506, 507 and 508 — not hosted here — with no seat and no guest. The SQL lives in
    /// Persistence/Sql/V990_aviator_classic_bot_settings.sql.
    /// </summary>
    public partial class AviatorClassicBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V990_aviator_classic_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
