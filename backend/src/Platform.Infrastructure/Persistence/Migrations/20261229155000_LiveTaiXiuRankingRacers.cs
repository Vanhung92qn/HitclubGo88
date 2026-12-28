using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live Tài Xỉu 2305's ranking has its virtual people (docs/cong/go88/HOP-DONG-LIVE.md §5.1): a new bot settings version in which its row
    /// has racers. The SQL lives in Persistence/Sql/V1127_live_taixiu_ranking_racers.sql.
    /// </summary>
    public partial class LiveTaiXiuRankingRacers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1127_live_taixiu_ranking_racers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
