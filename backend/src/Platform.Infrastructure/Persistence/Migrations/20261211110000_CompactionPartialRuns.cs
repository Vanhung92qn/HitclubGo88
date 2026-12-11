using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B3 of the operations upgrade: a compaction run that does not finish is closed for what it was — partly (it names the kinds of round
    /// the database refused) or abandoned (a later attempt found it open) — and a slot day a batch of the slots' kinds reached is never built
    /// again, the batch's run finished or not. The SQL lives in Persistence/Sql/V557_compaction_partial_runs.sql.
    /// </summary>
    public partial class CompactionPartialRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V557_compaction_partial_runs.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
