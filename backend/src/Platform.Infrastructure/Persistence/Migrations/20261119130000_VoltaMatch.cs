using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Volta 313 / Volta S 325 (docs/THIET-KE-VOLTA.md §B.5.5): what the pages show of the provider's matches, beside the round mirror —
    /// game.volta_match (teams, logos, start, finish, clip, hash, head-to-head) and game.volta_feed (the player page base, the feed's last
    /// frame, Volta S's jackpot as the provider shows it). No money. The SQL lives in Persistence/Sql/V457_volta_match.sql.
    /// </summary>
    public partial class VoltaMatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V457_volta_match.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
