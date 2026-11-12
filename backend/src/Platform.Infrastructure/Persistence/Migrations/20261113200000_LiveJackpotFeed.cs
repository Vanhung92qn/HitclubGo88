using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, live-core-4 step 1: the Sunwin feed keeps each round's jackpot as upstream says it (1955 amount, 1962 result, 1956
    /// amount and contribution), each written once — <c>game.live_round</c>. The SQL lives in Persistence/Sql/V388_live_jackpot_feed.sql.
    /// </summary>
    public partial class LiveJackpotFeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V388_live_jackpot_feed.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
