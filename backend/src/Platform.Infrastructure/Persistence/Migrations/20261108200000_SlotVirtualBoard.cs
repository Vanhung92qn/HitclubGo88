using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The slots' virtual boards (docs/THIET-KE-SLOT-LON.md section 19, VH1, VT1, VH3): game.slot_virtual_board, every slot game's switch
    /// on, and its setter, result_setter's. The SQL lives in Persistence/Sql/V350_slot_virtual_board.sql.
    /// </summary>
    public partial class SlotVirtualBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V350_slot_virtual_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
