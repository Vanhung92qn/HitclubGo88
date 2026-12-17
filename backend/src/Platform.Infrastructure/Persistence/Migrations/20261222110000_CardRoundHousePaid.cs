using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The house-paid leg of a card round (docs/cong/go88/HOP-DONG-CAO-RUA.md section 18, approved by the lead 2026-12-17): what a
    /// game lets the house pay into a round of its tables (game.card_game.house_bonus_stakes, 0 for every game there), what the
    /// house paid a round (game.card_round.house_paid), the check of that added NOT VALID and the assert-only trigger of its bound
    /// (GAM20). The SQL lives in Persistence/Sql/V761_card_round_house_paid.sql.
    /// </summary>
    public partial class CardRoundHousePaid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V761_card_round_house_paid.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
