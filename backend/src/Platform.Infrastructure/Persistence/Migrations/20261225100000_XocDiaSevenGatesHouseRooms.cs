using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa 2009's four house rooms, Long, Hổ, Sư, Phụng (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1): a round's room, a chat line's room
    /// and a set-cầu's room of 2009 one of its ten, on every database — the three CHECKs added back NOT VALID (no scan under the lock; V801
    /// validates them). The SQL lives in Persistence/Sql/V800_xocdia_seven_gates_house_rooms.sql.
    /// </summary>
    public partial class XocDiaSevenGatesHouseRooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V800_xocdia_seven_gates_house_rooms.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
