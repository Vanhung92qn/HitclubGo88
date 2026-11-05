using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Keno: the compaction and the statistics take its rounds, reference kind 21, escrow 64 (docs/THIET-KE-P7B.md,
    /// docs/THIET-KE-KENO.md section 4.12). The SQL lives in Persistence/Sql/V241_keno_compaction.sql.
    /// </summary>
    public partial class KenoCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V241_keno_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
