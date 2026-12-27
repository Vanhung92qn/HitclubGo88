using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sơn Tinh Thuỷ Tinh (625), the second Ktek slot of this line (chat 41, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V1030_sontinhthuytinh.sql.
    /// </summary>
    public partial class SonTinhThuyTinh : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1030_sontinhthuytinh.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
