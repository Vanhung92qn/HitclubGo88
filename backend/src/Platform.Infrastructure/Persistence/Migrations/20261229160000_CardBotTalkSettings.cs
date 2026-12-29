using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bots of the ten card games talk at their tables (docs/THIET-KE-BOT-GAME-BAI.md §13; the owner, 2026-12-29): a new bot settings
    /// version. The SQL lives in Persistence/Sql/V1132_card_bot_talk.sql.
    /// </summary>
    public partial class CardBotTalkSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1132_card_bot_talk.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
