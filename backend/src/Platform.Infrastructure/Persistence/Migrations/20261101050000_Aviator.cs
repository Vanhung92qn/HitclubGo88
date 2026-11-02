using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Aviator's tables, escrow kind 61, its lease and its switch (closed): new tables and reference rows, no lock a
    /// running round holds. The SQL lives in Persistence/Sql/V200_aviator.sql (docs/THIET-KE-AVIATOR.md section 5).
    /// </summary>
    public partial class Aviator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V200_aviator.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
