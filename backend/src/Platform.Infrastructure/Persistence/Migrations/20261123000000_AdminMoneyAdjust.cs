using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Money adjustments of a player's main account, phase 1 (docs/THIET-KE-NAP-RUT.md): the admin's orders, the NOLOGIN role
    /// money_adjuster that owns their write, the page's read, and the worker's grants. The SQL lives in
    /// Persistence/Sql/V475_admin_money_adjust.sql.
    /// </summary>
    public partial class AdminMoneyAdjust : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V475_admin_money_adjust.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
