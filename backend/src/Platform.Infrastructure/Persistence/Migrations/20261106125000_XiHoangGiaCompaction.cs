using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b takes Xi Dach's rounds (reference kind 23, escrow kind 66; docs/THIET-KE-XI-HOANG-GIA.md section 9): the compaction's
    /// functions as V291 (Ky Lan's, 20261106121000) left them, each with a Xi Dach branch beside Sun Rong's — stamped after V291 so that it
    /// is applied last and carries every branch. The SQL lives in Persistence/Sql/V261_xihoanggia_compaction.sql.
    /// </summary>
    public partial class XiHoangGiaCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V261_xihoanggia_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
