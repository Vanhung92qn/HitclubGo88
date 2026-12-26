using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Every ranking of the generation-B clients has its virtual people (chat 13, 2026-12-26): a new version of the bot settings that gives the
    /// games without a virtual top their racers. The SQL lives in Persistence/Sql/V995_ranking_racers.sql.
    /// </summary>
    public partial class CrowdRankingRacers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V995_ranking_racers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
