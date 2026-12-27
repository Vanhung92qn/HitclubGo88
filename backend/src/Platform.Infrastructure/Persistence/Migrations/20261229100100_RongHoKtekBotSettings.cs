using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rồng Hổ Ktek 2507's guests and their chat (ticket 50; docs/cong/go88/HOP-DONG-RONG-HO-3919.md §9): a new bot settings version with
    /// 2507's row — twelve seat names, a hundred and twenty standing guests, their chat and their top — taking no place from any other
    /// game. The SQL lives in Persistence/Sql/V1076_rongho_ktek_bot_settings.sql.
    /// </summary>
    public partial class RongHoKtekBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1076_rongho_ktek_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
