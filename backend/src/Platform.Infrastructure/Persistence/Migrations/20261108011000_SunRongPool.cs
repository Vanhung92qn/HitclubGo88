using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sun Rong's jackpot pool numbers, the owner's of 2026-11-08: seed 10,000,000, 100 basis points of every round's stakes, no
    /// cap, the pool back at the new seed. One row of data. The SQL lives in Persistence/Sql/V235_sunrong_pool.sql.
    /// </summary>
    public partial class SunRongPool : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V235_sunrong_pool.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
