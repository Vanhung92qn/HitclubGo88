using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xi Dach's admin board (docs/THIET-KE-XI-HOANG-GIA.md section 18.6): game.xidach_admin_table, a read-only SECURITY DEFINER window for
    /// backoffice_app owned by the NOLOGIN admin_board_reader. The SQL lives in Persistence/Sql/V263_xihoanggia_admin_board.sql.
    /// </summary>
    public partial class XiHoangGiaAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V263_xihoanggia_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
