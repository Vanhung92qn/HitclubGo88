using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Santa Hậu Đậu (gid 431, service "9780"), the cascade lane's second cc30 slot version (docs/THIET-KE-SLOT-CC30-CASCADE.md section 8): its 10 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V411_cc30slot_santa.sql.
    /// </summary>
    public partial class Cc30SlotSanta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V411_cc30slot_santa.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
