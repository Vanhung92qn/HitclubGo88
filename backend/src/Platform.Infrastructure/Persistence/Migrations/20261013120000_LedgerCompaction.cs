using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Ledger compaction (docs/THIET-KE-P7B.md): the role ledger_compactor and its functions, the statistics per player x
    /// game x day under a readable horizon (schema report), the append-only record of what compaction removed from each
    /// account, and indexes of rounds by the time they ended. The SQL lives in Persistence/Sql/V016_ledger_compaction.sql.
    /// </summary>
    public partial class LedgerCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V016_ledger_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Ledger migrations are forward-only: the compaction record is money's history.");
        }
    }
}
