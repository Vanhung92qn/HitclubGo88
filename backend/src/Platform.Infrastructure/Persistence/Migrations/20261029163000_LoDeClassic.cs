using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lo De (302): the state lottery's stations and calendar, its sheets kept for good, the readings of the two sources and
    /// the catalog of the three regions (docs/THIET-KE-LO-DE.md §5.2, §13 step 5). The SQL lives in
    /// Persistence/Sql/V132_lode_classic.sql.
    /// </summary>
    public partial class LoDeClassic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V132_lode_classic.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: draws hold money's history.");
        }
    }
}
