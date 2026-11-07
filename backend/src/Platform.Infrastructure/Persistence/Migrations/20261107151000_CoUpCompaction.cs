using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Co Up (gid 402; docs/THIET-KE-CO-UP.md section 12): the five shared functions rebuilt on their latest definitions on main
    /// (all five V321's, Chan's - rebuilt at the merge of origin/main b52caa0) with a Co Up branch
    /// each - reference kind 29, escrow kind 71, its moves deleted before its round - kind 29 in ledger.compaction_batch, an index and the
    /// compactor's column grants (never the arrangement). The SQL lives in Persistence/Sql/V331_coup_compaction.sql.
    /// </summary>
    public partial class CoUpCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V331_coup_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
