using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Lo De: the ledger compaction and the statistics take its draws as they take Rong Ho's rounds - reference kind 13,
    /// escrow 26, the newest draw of each stream or station kept (docs/THIET-KE-P7B.md). The SQL lives in
    /// Persistence/Sql/V131_lode_compaction.sql.
    /// </summary>
    public partial class LoDeCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V131_lode_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: draws hold money's history.");
        }
    }
}
