using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua Bonus 3012 on the chỉnh-cầu page: the cells a set carries, and the cells the board shows. The SQL lives in Persistence/Sql/V956_baucua_bonus_admin_cells.sql.
    /// </summary>
    public partial class BauCuaBonusAdminCells : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V956_baucua_bonus_admin_cells.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
