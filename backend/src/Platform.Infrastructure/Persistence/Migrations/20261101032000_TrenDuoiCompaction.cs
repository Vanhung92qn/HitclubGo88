using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b takes Trên Dưới's sessions (docs/THIET-KE-TREN-DUOI.md section 10): the compaction and the statistics. The SQL lives in
    /// Persistence/Sql/V181_trenduoi_compaction.sql.
    /// </summary>
    public partial class TrenDuoiCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V181_trenduoi_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
