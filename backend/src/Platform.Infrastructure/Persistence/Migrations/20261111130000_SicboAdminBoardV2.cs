using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo's admin page, version 2 (P8, read-only): the board replaced with each round's people from one helper, the round that
    /// ended last and the newest set results, plus the business day and one round as the page opens it - definer functions of
    /// admin_board_reader, no new table grant and no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V302_sicbo_admin_board_v2.sql.
    /// </summary>
    public partial class SicboAdminBoardV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V302_sicbo_admin_board_v2.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
