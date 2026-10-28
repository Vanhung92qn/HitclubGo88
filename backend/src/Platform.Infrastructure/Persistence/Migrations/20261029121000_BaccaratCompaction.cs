using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Baccarat: the ledger compaction and the statistics take its rounds as they take Rong Ho's - reference kind 11,
    /// escrow 24 (docs/THIET-KE-P7B.md). The SQL lives in Persistence/Sql/V151_baccarat_compaction.sql.
    /// </summary>
    public partial class BaccaratCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V151_baccarat_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
