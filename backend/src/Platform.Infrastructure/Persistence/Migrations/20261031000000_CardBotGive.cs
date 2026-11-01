using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// How much of a card game's rounds its bots give away, and how the others are dealt: three columns of a small table with
    /// their defaults, and the deal levers' journal naming two more levers. The SQL lives in Persistence/Sql/V098_card_bot_give.sql
    /// (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).
    /// </summary>
    public partial class CardBotGive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V098_card_bot_give.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
