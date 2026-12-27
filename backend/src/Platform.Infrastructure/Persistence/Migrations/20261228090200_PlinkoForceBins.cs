using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Plinko (608): an operator's order may name only bins the board has, 0 to 7 steps out from the middle. The SQL lives
    /// in Persistence/Sql/V892_plinko_force_bins.sql.
    /// </summary>
    public partial class PlinkoForceBins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V892_plinko_force_bins.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
