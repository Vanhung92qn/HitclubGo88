using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Chắn: the ledger compaction and the statistics take its rounds (reference kind 28, escrow kind 70) — the five chain
    /// functions rebuilt on V281 with Chắn's branch, a CHECK widened on a table of a few rows, an index, grants. The SQL lives in
    /// Persistence/Sql/V321_chan_compaction.sql (docs/THIET-KE-CHAN.md section 11).
    /// </summary>
    public partial class ChanCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V321_chan_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
