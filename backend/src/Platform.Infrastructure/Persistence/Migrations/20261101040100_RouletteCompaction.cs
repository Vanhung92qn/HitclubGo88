using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Roulette: the compaction and the statistics take its rounds, reference kind 17, escrow 60 (docs/THIET-KE-P7B.md).
    /// The SQL lives in Persistence/Sql/V191_roulette_compaction.sql.
    /// </summary>
    public partial class RouletteCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V191_roulette_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
