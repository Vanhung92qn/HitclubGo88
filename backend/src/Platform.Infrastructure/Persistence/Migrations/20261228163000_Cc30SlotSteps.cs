using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The steps of a few cc30 sessions in one read, so the family's admin page can draw their grids (chat 35, 2026-12-27). The SQL
    /// lives in Persistence/Sql/V963_cc30slot_steps.sql.
    /// </summary>
    public partial class Cc30SlotSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V963_cc30slot_steps.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
