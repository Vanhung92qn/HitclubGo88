using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Co Up's levers on a round's arrangement (gid 402; docs/THIET-KE-CO-UP.md section 11, step D1): the bias by label, the admin's
    /// orders, the log of what played on a round. The SQL lives in Persistence/Sql/V333_coup_levers.sql.
    /// </summary>
    public partial class CoUpLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V333_coup_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
