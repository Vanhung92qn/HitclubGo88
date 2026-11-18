using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bí Ngô Ma Quái (gid 429), the cc30 slot family's third version (docs/THIET-KE-SLOT-CC30-RESPIN.md section 7): its 10 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V392_cc30slot_bingo.sql.
    /// </summary>
    public partial class Cc30SlotBiNgo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V392_cc30slot_bingo.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
