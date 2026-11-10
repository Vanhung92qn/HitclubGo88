using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Ky Lan's admin page, version 2 (P8, read-only): the board replaced with each round's real players and the round that ended
    /// last, plus the business day and one round as the page opens it - definer functions of admin_board_reader, no new table grant
    /// and no lock a running round holds. The SQL lives in Persistence/Sql/V294_qilin_admin_board.sql.
    /// </summary>
    public partial class QilinAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V294_qilin_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
