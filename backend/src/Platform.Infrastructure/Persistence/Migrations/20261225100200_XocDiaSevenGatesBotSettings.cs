using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa 2009's guests in its four house rooms (the owner's ticket of 2026-12-18, step D): a new version of the bot settings with game
    /// 2009's row, and games 9 and 14 — not hosted here — with no seat and no guest. The SQL lives in
    /// Persistence/Sql/V802_xocdia_seven_gates_bot_settings.sql.
    /// </summary>
    public partial class XocDiaSevenGatesBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V802_xocdia_seven_gates_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
