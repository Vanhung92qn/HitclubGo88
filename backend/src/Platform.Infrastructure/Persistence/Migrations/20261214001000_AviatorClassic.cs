using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Aviator Classic (2506), the gen-B clients' plain plane (docs/cong/SO-LUAT-NHOM-A.md section 23): its lease row and its switch
    /// closed, on every database. The SQL lives in Persistence/Sql/V573_aviator_classic.sql.
    /// </summary>
    public partial class AviatorClassic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V573_aviator_classic.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
