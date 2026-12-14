using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live đời B, step L2a (docs/cong/THIET-KE-LIVE-DOI-B.md): Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 of the gen-B clients join the
    /// live games — the four CHECKs that admit only the live gids widened NOT VALID (V588 validates them in a transaction of its own), and
    /// the two games' lease rows and closed switches, on every database. No jackpot check widens. The SQL lives in
    /// Persistence/Sql/V587_live_genb_games.sql.
    /// </summary>
    public partial class LiveGenBGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V587_live_genb_games.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
