using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card-game intervention (P8, LAB): the deal bias by label, the one-round set hand and the journal of steered
    /// rounds — three new tables and grants, no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V093_card_deal_levers.sql (docs/THIET-KE-CAN-THIEP-GAME-BAI.md).
    /// </summary>
    public partial class CardDealLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V093_card_deal_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
