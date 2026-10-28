using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Rong Ho: the ledger compaction and the statistics take its rounds as they take Bau Cua's - reference kind 12,
    /// escrow 25 (docs/THIET-KE-P7B.md). The SQL lives in Persistence/Sql/V101_rongho_compaction.sql.
    /// </summary>
    public partial class RongHoCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V101_rongho_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
