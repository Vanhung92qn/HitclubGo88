using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hải Tặc's chains on the slots' admin board (docs/THIET-KE-SLOT-LON.md section 18, HT14): game.admin_slot_board rebuilt from V222 with
    /// the chains started in a span, those at x2 and what free spins paid. The SQL lives in Persistence/Sql/V228_haitac_admin.sql.
    /// </summary>
    public partial class BigSlotHaiTacAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V228_haitac_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
