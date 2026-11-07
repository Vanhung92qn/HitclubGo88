using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hải Tặc (217), the fourth and last big slot (docs/THIET-KE-SLOT-LON.md section 18): its jackpots and its switch closed. The SQL
    /// lives in Persistence/Sql/V225_haitac.sql.
    /// </summary>
    public partial class BigSlotHaiTac : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V225_haitac.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
