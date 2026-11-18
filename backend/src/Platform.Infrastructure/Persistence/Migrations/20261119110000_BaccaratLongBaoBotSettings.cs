using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Baccarat Long Bảo (gid 328, Đợt Live 2) joins the bot settings: a new version on the newest, every standing game copied and game 328's
    /// row added — Baccarat Live 324's of the seed (docs/THIET-KE-QUAN-LY-BOT.md §16; docs/THIET-KE-BACCARAT-LONG-BAO.md §7.5). The SQL lives in
    /// Persistence/Sql/V453_baccarat_longbao_bot_settings.sql.
    /// </summary>
    public partial class BaccaratLongBaoBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V453_baccarat_longbao_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Bot settings migrations are forward-only: a version is never taken back.");
        }
    }
}
