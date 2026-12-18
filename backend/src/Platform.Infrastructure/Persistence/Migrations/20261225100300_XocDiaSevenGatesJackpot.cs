using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa 2009's Phoenix jackpot, "Hũ Phụng" (the lead approved the plan 2026-12-18): 2009's pool, the round's four slot cells and
    /// their CHECK (NOT VALID), the pop's gate and its asserts, the operator's ask and the admin board. The SQL lives in
    /// Persistence/Sql/V803_xocdia_seven_gates_jackpot.sql.
    /// </summary>
    public partial class XocDiaSevenGatesJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V803_xocdia_seven_gates_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
