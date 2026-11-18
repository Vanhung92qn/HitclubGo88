using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Frankenstein (gid 433), the cc30 slot family's fourth version (docs/THIET-KE-SLOT-CC30-RESPIN.md section 8): its 10 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V393_cc30slot_frankenstein.sql.
    /// </summary>
    public partial class Cc30SlotFrankenstein : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V393_cc30slot_frankenstein.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
