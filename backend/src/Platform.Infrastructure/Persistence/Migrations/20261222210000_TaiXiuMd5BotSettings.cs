using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5's virtual table (Phiếu B M2, 2026-12-17): a new version of the bot settings with game 2100's row — the guests it shows
    /// betting and chatting, display only. The SQL lives in Persistence/Sql/V771_taixiu_md5_bot_settings.sql.
    /// </summary>
    public partial class TaiXiuMd5BotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V771_taixiu_md5_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
