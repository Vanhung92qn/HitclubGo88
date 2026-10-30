using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lo De's admin pages, one a game (docs/THIET-KE-LO-DE.md §20.6): the board, replaced — each newest settled draw with its
    /// whole sheet, 302's draws not settled yet — and Lo De Nhanh's draws on sale with their tickets, which the admin maps number
    /// by number; both admin_board_reader's. The SQL lives in Persistence/Sql/V134_lode_admin_pages.sql.
    /// </summary>
    public partial class LoDeAdminPages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V134_lode_admin_pages.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: draws hold money's history.");
        }
    }
}
