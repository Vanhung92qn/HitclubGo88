using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Thuy Cung (205), the second big slot (docs/THIET-KE-SLOT-LON.md section 16): its jackpots, its switch closed, and the index
    /// its ranking reads. The SQL lives in Persistence/Sql/V223_thuycung.sql.
    /// </summary>
    public partial class BigSlotThuyCung : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V223_thuycung.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
