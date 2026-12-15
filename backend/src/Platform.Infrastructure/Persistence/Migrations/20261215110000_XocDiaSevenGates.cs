using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa SevenGates (2009), the Hitclub and Go88 Xóc Đĩa at the classic tables (docs/cong/go88/HOP-DONG-XOC-DIA.md §18 H2): its
    /// lease row and its switch closed, and a round's room and a chat line's room one of its six, on every database — the two CHECKs added
    /// back NOT VALID (no scan under the lock; V609 validates them). The SQL lives in Persistence/Sql/V585_xocdia_seven_gates.sql.
    /// </summary>
    public partial class XocDiaSevenGates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V585_xocdia_seven_gates.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
