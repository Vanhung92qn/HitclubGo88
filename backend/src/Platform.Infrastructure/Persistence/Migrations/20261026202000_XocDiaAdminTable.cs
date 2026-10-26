using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The read-only Xóc Đĩa admin board function (game.xocdia_admin_table, per game + room) the chỉnh-cầu page polls —
    /// P8, LAB. Function + grant only, no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V092_xocdia_admin_table.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.1).
    /// </summary>
    public partial class XocDiaAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V092_xocdia_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
