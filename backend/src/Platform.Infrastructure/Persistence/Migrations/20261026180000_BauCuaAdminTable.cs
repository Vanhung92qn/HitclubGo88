using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Bầu Cua admin board read: a read-only SECURITY DEFINER function game.baucua_admin_table returning the live round,
    /// per-gate stakes, recent results, pending set-result and jackpot meter for the redesigned chỉnh-cầu page. Function +
    /// grant only; no table touched. The SQL lives in Persistence/Sql/V048_baucua_admin_table.sql.
    /// </summary>
    public partial class BauCuaAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V048_baucua_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
