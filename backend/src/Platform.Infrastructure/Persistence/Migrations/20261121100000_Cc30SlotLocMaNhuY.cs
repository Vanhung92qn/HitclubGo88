using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lộc Mã Như Ý (gid 333), the cc30 slot family's tenth version (docs/THIET-KE-LOC-MA-NHU-Y.md): its 10 jackpots and
    /// its switch CLOSED, served by each player's session. The SQL lives in Persistence/Sql/V420_cc30slot_locmanhuy.sql.
    /// </summary>
    public partial class Cc30SlotLocMaNhuY : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V420_cc30slot_locmanhuy.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
