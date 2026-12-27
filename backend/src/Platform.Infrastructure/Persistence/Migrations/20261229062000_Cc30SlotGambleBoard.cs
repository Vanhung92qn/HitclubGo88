using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot panel keeps a version's gamble out of its machine's return (chat 46, 2026-12-28). The SQL lives in
    /// Persistence/Sql/V1057_cc30slot_gamble_board.sql.
    /// </summary>
    public partial class Cc30SlotGambleBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1057_cc30slot_gamble_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
