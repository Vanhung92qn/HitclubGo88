using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family's tenth bet level (docs/THIET-KE-SLOT-CC30-RESPIN.md section 4, L2): a pool, a session and a carry of bet
    /// level 1 to 10, the client keying the tenth "a". The SQL lives in Persistence/Sql/V390_cc30slot_ten_levels.sql.
    /// </summary>
    public partial class Cc30SlotTenLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V390_cc30slot_ten_levels.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
