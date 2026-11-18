using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, C1 (docs/THIET-KE-LIVE.md §4.4): <c>game.live_round</c> takes the nine live games, keeps the round's wire
    /// key and the database's own instant of the result, and asserts its result is written once; differing results go to
    /// <c>game.live_round_conflict</c>; the video ticket table takes the nine games. No money, no ledger kind. The SQL lives in
    /// Persistence/Sql/V353_live_feed_nine_games.sql.
    /// </summary>
    public partial class LiveFeedNineGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V353_live_feed_nine_games.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
