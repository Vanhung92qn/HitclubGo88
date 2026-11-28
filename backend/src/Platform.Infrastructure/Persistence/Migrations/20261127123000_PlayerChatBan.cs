using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's player detail page, part B3 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §5): a person whose chat is closed, everywhere or by game — player_admin's
    /// identity.admin_ban_chat and identity.admin_lift_chat_bans. The SQL lives in Persistence/Sql/V543_player_chat_ban.sql.
    /// </summary>
    public partial class PlayerChatBan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V543_player_chat_ban.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
