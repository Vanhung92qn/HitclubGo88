using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Kim Cương 2202 and Thần Tài 2204 show virtual pops in their jackpot history (chat 13, 2026-12-26). The SQL lives in
    /// Persistence/Sql/V996_slot_virtual_board_gen_b.sql.
    /// </summary>
    public partial class SlotVirtualBoardGenB : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V996_slot_virtual_board_gen_b.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
