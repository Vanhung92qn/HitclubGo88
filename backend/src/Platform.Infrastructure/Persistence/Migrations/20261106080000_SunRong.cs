using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sun Rong's tables, escrow kind 63, its lease, its jackpot's pool and its switch (closed): new tables and reference rows, no
    /// lock a running round holds. The SQL lives in Persistence/Sql/V230_sunrong.sql (docs/THIET-KE-SUN-RONG.md section 5).
    /// </summary>
    public partial class SunRong : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V230_sunrong.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
