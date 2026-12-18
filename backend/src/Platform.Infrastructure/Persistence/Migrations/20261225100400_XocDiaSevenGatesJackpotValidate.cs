using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V803's slot CHECK validated in a transaction of its own (SHARE UPDATE EXCLUSIVE: the hosts' rounds go on), as V801 is to V800. The
    /// SQL lives in Persistence/Sql/V804_xocdia_seven_gates_jackpot_validate.sql.
    /// </summary>
    public partial class XocDiaSevenGatesJackpotValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V804_xocdia_seven_gates_jackpot_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
