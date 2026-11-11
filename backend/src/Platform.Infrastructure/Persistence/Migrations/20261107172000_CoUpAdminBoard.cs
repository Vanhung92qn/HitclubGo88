using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Co Up's admin page reads (gid 402; docs/THIET-KE-CO-UP.md section 11.2, step D3): the board and one round, owned by admin_board_reader. The SQL lives in Persistence/Sql/V335_coup_admin_board.sql.
    /// </summary>
    public partial class CoUpAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V335_coup_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
