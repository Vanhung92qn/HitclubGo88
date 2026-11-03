using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Roulette's admin board: one read-only SECURITY DEFINER function owned by admin_board_reader — the newest round (its number only once closed), its gates and real bettors, the last
    /// settled numbers, the pending set result. The SQL lives in Persistence/Sql/V192_roulette_admin_table.sql (docs/THIET-KE-ROULETTE.md §4.13).
    /// </summary>
    public partial class RouletteAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V192_roulette_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
