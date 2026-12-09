using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b takes Lô Đề Nhanh's set results with their draws: ledger.compact_rounds counts and deletes the game.lode_result_override
    /// rows of a batch's draws before the draws, whose foreign key refused every batch with one among them (23503). The SQL lives in
    /// Persistence/Sql/V555_compaction_lode_set_results.sql.
    /// </summary>
    public partial class CompactionLoDeSetResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V555_compaction_lode_set_results.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
