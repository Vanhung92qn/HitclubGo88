using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b for Xóc Đĩa: the ledger compaction and the statistics take its rounds as they take Sicbo's and Bầu Cua's -
    /// reference kind 6, escrow 22 - keeping the newest round of each room (docs/THIET-KE-P7B.md). Built on V022: the
    /// five shared functions keep Bầu Cua's branches. The SQL lives in Persistence/Sql/V024_xocdia_compaction.sql.
    /// </summary>
    public partial class XocDiaCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V024_xocdia_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
