using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5's virtual table at Tài Xỉu's size and its virtual top (Phiếu B M4, 2026-12-18): a new version of the bot settings with game
    /// 2100's guests and top moved where they are still V771's. The SQL lives in Persistence/Sql/V773_taixiu_md5_bot_settings_peak.sql.
    /// </summary>
    public partial class TaiXiuMd5BotSettingsPeak : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V773_taixiu_md5_bot_settings_peak.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
