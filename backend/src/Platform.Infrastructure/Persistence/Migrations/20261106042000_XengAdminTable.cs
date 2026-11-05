using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xèng's admin board: one read-only SECURITY DEFINER function owned by admin_board_reader — the newest round (its result only once closed), its gates and real bettors, the last
    /// settled rounds, the pending set result. The SQL lives in Persistence/Sql/V252_xeng_admin_table.sql (docs/THIET-KE-XENG.md §4.11).
    /// </summary>
    public partial class XengAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V252_xeng_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
