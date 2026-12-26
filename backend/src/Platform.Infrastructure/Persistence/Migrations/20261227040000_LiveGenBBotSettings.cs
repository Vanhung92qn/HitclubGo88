using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The virtual tables of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306: a new version of the bot settings with the two games' rows, and games 305 and
    /// 306 — not hosted here — with no seat and no guest. The SQL lives in Persistence/Sql/V810_live_gen_b_bot_settings.sql.
    /// </summary>
    public partial class LiveGenBBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V810_live_gen_b_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
