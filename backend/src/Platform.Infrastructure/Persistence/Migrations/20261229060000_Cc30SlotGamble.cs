using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family's gamble: gg opens a session of its own, of one step (chat 46, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V1055_cc30slot_gamble.sql.
    /// </summary>
    public partial class Cc30SlotGamble : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1055_cc30slot_gamble.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
