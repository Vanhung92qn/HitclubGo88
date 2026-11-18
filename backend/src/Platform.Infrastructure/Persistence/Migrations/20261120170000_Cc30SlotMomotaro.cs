using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Momotaro (gid 432), the cc30 slot family's fifth version on the respin lane (docs/THIET-KE-SLOT-CC30-RESPIN.md section 9): its 10 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V394_cc30slot_momotaro.sql.
    /// </summary>
    public partial class Cc30SlotMomotaro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V394_cc30slot_momotaro.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
