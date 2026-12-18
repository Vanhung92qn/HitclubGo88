using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V800's three room CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: the hosts' rounds, bets, chat and set-cầu
    /// go on), as V609 is to V585. The SQL lives in Persistence/Sql/V801_xocdia_seven_gates_house_rooms_validate.sql.
    /// </summary>
    public partial class XocDiaSevenGatesHouseRoomsValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V801_xocdia_seven_gates_house_rooms_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
