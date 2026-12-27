using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The cc30 slot family's own list of its versions, so that one with no jackpot pool is still a game the admin panel
    /// knows (chat 49, 2026-12-28). The SQL lives in Persistence/Sql/V1071_cc30slot_version.sql.
    /// </summary>
    public partial class Cc30SlotVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1071_cc30slot_version.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
