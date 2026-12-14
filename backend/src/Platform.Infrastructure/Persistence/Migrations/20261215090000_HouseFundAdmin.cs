using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5 (2100) step M4, the admin's house fund levers: a move's own key (request_id, no default), backoffice_app writing a
    /// waiting move and reading the moves, and the admin page's window onto a fund (game.house_fund_admin, SECURITY DEFINER, owned by
    /// admin_board_reader). The SQL lives in Persistence/Sql/V582_house_fund_admin.sql.
    /// </summary>
    public partial class HouseFundAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V582_house_fund_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
