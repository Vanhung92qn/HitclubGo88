using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b compacts the card tables by closed table (docs/THIET-KE-P7B-BAN-BAI.md, step 12 part (b)): ledger.compaction_batch takes
    /// kind 10 with columns of its own for the tables, ledger.compactable_card_tables names what a run may compact and
    /// ledger.compact_card_tables (a writer of ledger_compactor) checks and compacts a batch of them, whole or not at all. The SQL
    /// lives in Persistence/Sql/V506_card_table_compaction.sql.
    /// </summary>
    public partial class CardTableCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V506_card_table_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
