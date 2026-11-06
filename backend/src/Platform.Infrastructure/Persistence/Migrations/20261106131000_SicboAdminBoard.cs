using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo's admin board (docs/THIET-KE-SICBO-ADMIN.md section 3.5): the round, its gates, its people, sixty settled rounds and
    /// the set results; the house's net over business days. The SQL lives in
    /// Persistence/Sql/V301_sicbo_admin_board.sql.
    /// </summary>
    public partial class SicboAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V301_sicbo_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
