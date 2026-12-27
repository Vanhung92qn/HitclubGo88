using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Plinko (608) for the admin panel: an operator's ordered jackpot pop on game.plinko_force, and the grants the admin
    /// host needs to read the game and pull its two levers. The SQL lives in Persistence/Sql/V891_plinko_admin.sql.
    /// </summary>
    public partial class PlinkoAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V891_plinko_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
