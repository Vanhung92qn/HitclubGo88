using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P7b takes Sun Rong's rounds, on main's newest chain (V251): a CHECK widened, an index on its new table, grants, functions
    /// replaced; no lock a running round holds. The SQL lives in Persistence/Sql/V231_sunrong_compaction.sql.
    /// </summary>
    public partial class SunRongCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V231_sunrong_compaction.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
