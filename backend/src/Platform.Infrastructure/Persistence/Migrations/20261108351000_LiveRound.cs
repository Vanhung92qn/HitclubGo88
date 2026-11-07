using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live games (gid 305, 306, docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, Pha B): <c>game.live_round</c>, the upstream round
    /// mirror the worker's feed keeps — a round opens for betting (cmd 1955) and its Dealer result is known (cmd 1956). The
    /// source of truth for the result our game host settles against; no money here. The SQL lives in
    /// Persistence/Sql/V351_live_round.sql. V351: the Live lane's own number (block V350-V359).
    /// </summary>
    public partial class LiveRound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V351_live_round.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
