using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hắc Thoại Ngộ Không (621), the cc30 slot family's second version of this line (ticket 36, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V1001_ngokhong.sql.
    /// </summary>
    public partial class NgoKhong : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1001_ngokhong.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
