using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Qilin's tables, escrow kind 68, its lease and its switch (closed): new tables and reference rows, no lock a running round
    /// holds. The SQL lives in Persistence/Sql/V290_qilin.sql (docs/THIET-KE-QILIN.md section 7).
    /// </summary>
    public partial class Qilin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V290_qilin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
