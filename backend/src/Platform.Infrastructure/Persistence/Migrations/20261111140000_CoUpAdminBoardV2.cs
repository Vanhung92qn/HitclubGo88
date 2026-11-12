using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Co Up's admin page, version 2: the players as the page shows them, each open table's last round, the business day - reads only,
    /// owned by admin_board_reader, executed by backoffice_app. The SQL lives in Persistence/Sql/V337_coup_admin_board_v2.sql
    /// (docs/THIET-KE-CO-UP.md section 11.7).
    /// </summary>
    public partial class CoUpAdminBoardV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V337_coup_admin_board_v2.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
