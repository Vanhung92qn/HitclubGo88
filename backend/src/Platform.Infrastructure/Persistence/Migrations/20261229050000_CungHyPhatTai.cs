using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cung Hỷ Phát Tài (629), a Ktek slot of this line (chat 45, 2026-12-28). The SQL lives in
    /// Persistence/Sql/V1050_cunghyphattai.sql.
    /// </summary>
    public partial class CungHyPhatTai : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1050_cunghyphattai.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
