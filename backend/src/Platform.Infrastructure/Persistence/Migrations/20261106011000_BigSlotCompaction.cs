using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for the big slots' X2 (docs/THIET-KE-SLOT-LON.md section 10): the ledger compaction and the statistics take X2's
    /// gambles (reference kind 19, escrow 62), and read a big slot's free spins and bonus rounds right. The SQL lives in
    /// Persistence/Sql/V221_bigslot_compaction.sql.
    /// </summary>
    public partial class BigSlotCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V221_bigslot_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: spins and gambles hold money's history.");
        }
    }
}
