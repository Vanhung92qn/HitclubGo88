using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo Super under the canonical id 3407 (docs/cong/go88/THIET-KE-SICBO-SUPER.md): its switch, closed, its lease row, and the one
    /// thing Dragon has not — game.sicbo_round_rich_gate, the gates "Tụ Phú Quý" raises at the close. The SQL lives in
    /// Persistence/Sql/V1009_sicbo_super.sql.
    /// </summary>
    public partial class SicboSuper : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1009_sicbo_super.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
