using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Bắn Cá (docs/THIET-KE-BAN-CA.md section 13): the ledger compaction and the statistics take its closed sessions -
    /// reference kind 30, escrow kind 72 - with their batches, bullets and catches; an empty escrow of a refused buy-in is
    /// swept. Each function is rebuilt on its newest definition (V265's compact_rounds, V281's four others). The SQL lives in
    /// Persistence/Sql/V341_banca_compaction.sql.
    /// </summary>
    public partial class BanCaCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V341_banca_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
