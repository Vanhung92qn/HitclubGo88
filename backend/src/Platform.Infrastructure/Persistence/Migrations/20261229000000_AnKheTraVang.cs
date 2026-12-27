using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Ăn Khế Trả Vàng (624), the second Ktek slot of this line (ticket 40, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V1025_an_khe_tra_vang.sql.
    /// </summary>
    public partial class AnKheTraVang : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1025_an_khe_tra_vang.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
