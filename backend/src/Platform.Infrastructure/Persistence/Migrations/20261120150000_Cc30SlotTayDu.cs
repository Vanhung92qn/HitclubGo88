using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tây Du (gid 412), the cc30 slot family's version of rows that open (docs/THIET-KE-SLOT-CC30-WAYS.md section 4): its 18 jackpots and its
    /// switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V401_cc30slot_taydu.sql.
    /// </summary>
    public partial class Cc30SlotTayDu : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V401_cc30slot_taydu.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
