using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lân Sinh Phú Quý (gid 330), the cc30 slot family's fourth version (docs/THIET-KE-SLOT-CC30-WAYS.md section 3): its 40 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V400_cc30slot_lansinh.sql.
    /// </summary>
    public partial class Cc30SlotLanSinh : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V400_cc30slot_lansinh.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
