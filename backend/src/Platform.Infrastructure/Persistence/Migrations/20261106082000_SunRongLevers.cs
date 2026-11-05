using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sun Rong's admin levers (P8, LAB): the set-result orders, the set function owned by result_setter and the board owned by
    /// admin_board_reader; a new table of a few rows, functions and grants, no lock a running round holds. The SQL lives in
    /// Persistence/Sql/V232_sunrong_levers.sql.
    /// </summary>
    public partial class SunRongLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V232_sunrong_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
