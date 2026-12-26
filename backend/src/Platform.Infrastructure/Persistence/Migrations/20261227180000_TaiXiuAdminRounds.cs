using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu's admin page: the round on the table with its real and crowd money apart, a round whole, the business day and the newest
    /// hundred rounds — three read-only definer functions of admin_board_reader. The SQL lives in Persistence/Sql/V970_taixiu_admin_rounds.sql.
    /// </summary>
    public partial class TaiXiuAdminRounds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V970_taixiu_admin_rounds.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
