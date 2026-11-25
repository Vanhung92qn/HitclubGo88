using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card tables' table-stack rounds counted in report.player_day (docs/THIET-KE-P7B-BAN-BAI.md, step 12 part (a)): the table
    /// report.rollup_supplement, the functions that shape those rounds and add a rolled-up day's (report.supplement_day, a writer of
    /// ledger_compactor), and report.player_lifetime with them. No statistics are written here: the worker supplements each day. The SQL
    /// lives in Persistence/Sql/V505_table_stack_statistics.sql.
    /// </summary>
    public partial class TableStackStatistics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V505_table_stack_statistics.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
