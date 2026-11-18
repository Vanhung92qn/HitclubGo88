using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tứ Thần Thú (gid 411, service "9966"), a cc30 slot version of the cascade lane (docs/THIET-KE-SLOT-CC30-CASCADE.md section 7): its 8 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V410_cc30slot_tuthanthu.sql.
    /// </summary>
    public partial class Cc30SlotTuThanThu : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V410_cc30slot_tuthanthu.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
