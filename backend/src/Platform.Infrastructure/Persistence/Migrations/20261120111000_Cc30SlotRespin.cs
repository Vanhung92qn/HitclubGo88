using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family's respin (docs/THIET-KE-SLOT-CC30-RESPIN.md section 4, L1): a session may wait for rg and a step may be one
    /// (command 5). The SQL lives in Persistence/Sql/V391_cc30slot_respin.sql.
    /// </summary>
    public partial class Cc30SlotRespin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V391_cc30slot_respin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
