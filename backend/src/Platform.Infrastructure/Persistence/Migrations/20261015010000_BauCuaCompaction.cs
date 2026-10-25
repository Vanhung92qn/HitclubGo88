using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Bau Cua: the ledger compaction and the statistics take its rounds as they take Sicbo's - reference kind 7,
    /// escrow 23 (docs/THIET-KE-P7B.md). The SQL lives in Persistence/Sql/V022_baucua_compaction.sql.
    /// </summary>
    public partial class BauCuaCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V022_baucua_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
