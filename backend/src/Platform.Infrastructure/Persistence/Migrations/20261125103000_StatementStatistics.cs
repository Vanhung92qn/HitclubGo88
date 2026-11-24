using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Statement statistics (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #11): the pg_stat_statements extension, whose library the server loads
    /// (deploy/compose.yml). The SQL lives in Persistence/Sql/V503_statement_statistics.sql.
    /// </summary>
    public partial class StatementStatistics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V503_statement_statistics.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
