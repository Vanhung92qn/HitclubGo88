using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Plinko (608), the Hitclub and Go88 vgs_270 (docs/cong/go88/HOP-DONG-PLINKO.md): its jackpot pools, its spins, the
    /// "Thử Vận May" meter and tries, an operator's levers, and its switch, closed. The SQL lives in
    /// Persistence/Sql/V890_plinko.sql.
    /// </summary>
    public partial class Plinko : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V890_plinko.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
