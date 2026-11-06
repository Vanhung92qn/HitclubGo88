using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Qilin's levers (P8, lab): the admin's set result by tile (and three alike) and auto-lose at the close, the orders' table, the set
    /// function owned by result_setter and the board owned by admin_board_reader. The SQL lives in Persistence/Sql/V292_qilin_levers.sql.
    /// </summary>
    public partial class QilinLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V292_qilin_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
