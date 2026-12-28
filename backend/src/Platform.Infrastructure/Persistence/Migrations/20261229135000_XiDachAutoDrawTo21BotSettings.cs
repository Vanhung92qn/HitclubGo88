using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Dách AutoDrawTo21 2422's guests and their chat (docs/cong/THIET-KE-XI-DACH-DOI-B.md §12): a new bot settings version with 2422's
    /// row — twelve seat names, their chat and their top — taking no place from any other game. The SQL lives in
    /// Persistence/Sql/V1125_xidach_auto_draw_bot_settings.sql.
    /// </summary>
    public partial class XiDachAutoDrawTo21BotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1125_xidach_auto_draw_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
