using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua's admin page, its second version: the round's players and the guests' money, the day, one round, the jackpot's orders. The SQL lives in Persistence/Sql/V982_baucua_admin_board.sql.
    /// </summary>
    public partial class BauCuaAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V982_baucua_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
