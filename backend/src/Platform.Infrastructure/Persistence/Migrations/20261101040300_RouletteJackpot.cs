using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Roulette's jackpot, model A: its pool, the gates of an ask widened to the numbers', the admin's ask. No ledger: a number beside the game. The SQL lives in Persistence/Sql/V193_roulette_jackpot.sql
    /// (docs/THIET-KE-ROULETTE.md §4.15).
    /// </summary>
    public partial class RouletteJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V193_roulette_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
