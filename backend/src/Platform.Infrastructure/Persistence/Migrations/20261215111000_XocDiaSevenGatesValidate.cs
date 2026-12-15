using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V585's two room CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: the hosts' rounds, bets and chat go on), as
    /// V588 is to V587. The SQL lives in Persistence/Sql/V609_xocdia_seven_gates_validate.sql.
    /// </summary>
    public partial class XocDiaSevenGatesValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V609_xocdia_seven_gates_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
