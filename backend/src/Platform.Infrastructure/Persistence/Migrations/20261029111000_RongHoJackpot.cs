using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Rong Ho's jackpot, model A, LAB ONLY: its pool row in game.jackpot_pool (the owner's numbers: seed 50,000,000, 650 basis
    /// points, no cap) and the admin's ask function (game.admin_ask_rongho_jackpot). One row, a function and grants, no lock a
    /// running round holds. The SQL lives in Persistence/Sql/V103_rongho_jackpot.sql (docs/THIET-KE-RONG-HO.md section 8).
    /// </summary>
    public partial class RongHoJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V103_rongho_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
