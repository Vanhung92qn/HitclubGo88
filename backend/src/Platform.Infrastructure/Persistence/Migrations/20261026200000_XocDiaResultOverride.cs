using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Relaxes Xóc Đĩa's result-immutability trigger so the game host may force a round's result at the close (admin
    /// set-cầu / auto-thua, LAB) — the four coins (and their commitment key + md5) may change only in the 1 -> 2 close,
    /// per room, and stay immutable once the round is closed; also grants platform_app UPDATE of those columns. A
    /// CREATE OR REPLACE of one assert-only trigger + a column grant; no new object, no lock a running round holds. The
    /// SQL lives in Persistence/Sql/V090_xocdia_result_override.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
    /// </summary>
    public partial class XocDiaResultOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V090_xocdia_result_override.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
