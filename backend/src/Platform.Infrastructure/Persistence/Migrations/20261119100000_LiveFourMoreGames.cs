using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Đợt Live 2 (live-core-10; the owner, 2026-11-18): Volta 313, Volta S 325, Baccarat Long Bảo C5 328 and Roulette C5 435 join
    /// the live games — the four CHECKs that admit only the live gids widened once, in the core, and the four games' lease rows and
    /// closed switches. No jackpot check widens. The SQL lives in Persistence/Sql/V450_live_four_more_games.sql.
    /// </summary>
    public partial class LiveFourMoreGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V450_live_four_more_games.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
