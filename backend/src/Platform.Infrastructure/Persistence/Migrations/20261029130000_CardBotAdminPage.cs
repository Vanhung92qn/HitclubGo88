using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card-game bots' full admin: the rank of each label under a deal bias, per card game — four columns of a small
    /// table with their defaults — and read-only columns of the card tables for the bots' page. The SQL lives in
    /// Persistence/Sql/V097_card_bot_admin_page.sql (docs/THIET-KE-BOT-GAME-BAI.md §7.1, §7.2).
    /// </summary>
    public partial class CardBotAdminPage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V097_card_bot_admin_page.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
