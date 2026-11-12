using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, C2 (docs/THIET-KE-LIVE.md §5): the one money layer of the nine live games — <c>game.live_bet_round</c> (our
    /// round on a Dealer round, its window fixed at its open), <c>game.live_bet_player</c>, <c>game.live_bet</c> with their
    /// assert-only triggers, the escrow kind 73 (<c>live_round_escrow</c>), the nine games' lease rows and their switches, closed.
    /// The SQL lives in Persistence/Sql/V354_live_money.sql.
    /// </summary>
    public partial class LiveMoney : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V354_live_money.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
