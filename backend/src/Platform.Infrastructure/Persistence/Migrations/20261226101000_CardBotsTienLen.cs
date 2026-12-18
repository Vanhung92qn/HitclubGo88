using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tiến Lên 2001's and 3001's bots on (the lead's ticket, 2026-12-18): their rows of game.card_bot_settings, each bot playing the rules
    /// of its table. The SQL lives in Persistence/Sql/V765_card_bots_tien_len.sql.
    /// </summary>
    public partial class CardBotsTienLen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V765_card_bots_tien_len.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
