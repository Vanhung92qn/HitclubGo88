using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, C2.5b (docs/THIET-KE-LIVE.md §5.10): P7b for the live games' rounds — reference kind 32, escrow kind 73.
    /// <c>report.round_positions</c>, <c>ledger.compactable_rounds</c>, <c>ledger.overdue_rounds</c>, <c>ledger.compact_rounds</c> and
    /// <c>ledger.sweep_orphan_escrows</c> rebuilt on V341's and V345's with the live rounds' branches, the batch kind check widened,
    /// the ended rounds indexed, and the columns the compactor and the admin boards read granted.
    /// The SQL lives in Persistence/Sql/V357_live_compaction.sql.
    /// </summary>
    public partial class LiveCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V357_live_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
