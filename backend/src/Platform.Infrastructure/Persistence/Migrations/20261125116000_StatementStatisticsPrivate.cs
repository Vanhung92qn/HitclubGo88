using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The statement statistics are the owner's alone (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #11): PUBLIC's SELECT on pg_stat_statements and
    /// pg_stat_statements_info, and its EXECUTE on the functions under them, which V503's CREATE EXTENSION kept, are revoked; nothing is
    /// granted. The SQL lives in Persistence/Sql/V516_statement_statistics_private.sql.
    /// </summary>
    public partial class StatementStatisticsPrivate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V516_statement_statistics_private.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
