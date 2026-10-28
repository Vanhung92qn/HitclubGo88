using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rong Ho's admin set result for one round (game.rongho_result_override: a coup kind or the two cards, consumed at the
    /// close with precedence over auto-lose) and the read-only admin board function (game.rongho_admin_table) - P8, LAB. A new
    /// table, a function and grants, no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V102_rongho_result_override.sql (docs/THIET-KE-RONG-HO.md section 8).
    /// </summary>
    public partial class RongHoResultOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V102_rongho_result_override.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
