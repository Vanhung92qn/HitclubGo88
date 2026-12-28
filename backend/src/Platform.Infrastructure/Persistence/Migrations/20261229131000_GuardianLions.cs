using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sư Tử Hộ Vệ (634), the third Ktek slot v3 of this line (chat 51, 2026-12-28). The SQL lives in
    /// Persistence/Sql/V1081_guardianlions.sql.
    /// </summary>
    public partial class GuardianLions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1081_guardianlions.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
