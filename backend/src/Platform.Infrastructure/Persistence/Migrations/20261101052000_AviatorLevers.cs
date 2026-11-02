using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Aviator's levers on the crash point: a new table of a few rows, the round's guard replaced, two definer functions and their
    /// grants; no lock a running round holds. The SQL lives in Persistence/Sql/V202_aviator_levers.sql.
    /// </summary>
    public partial class AviatorLevers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V202_aviator_levers.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
