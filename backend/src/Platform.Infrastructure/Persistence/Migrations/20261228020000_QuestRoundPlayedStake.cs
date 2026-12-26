using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A quest's "cược đủ N xu" counts what the player played, never what came back to it unplayed inside the round (ticket 06, package 1b;
    /// the lead, 2026-12-27): lobby.quest_round.stake may be 0, the round itself still counted. The SQL lives in
    /// Persistence/Sql/V840_quest_round_played_stake.sql.
    /// </summary>
    public partial class QuestRoundPlayedStake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V840_quest_round_played_stake.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
