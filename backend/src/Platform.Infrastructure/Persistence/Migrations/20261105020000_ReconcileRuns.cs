using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The ledger reconciliation's runs, kept for a week in report.reconcile_run for the admin's "Vận hành" page. The SQL
    /// lives in Persistence/Sql/V212_reconcile_runs.sql (docs/THIET-KE-ADMIN-GAME-BAI.md §8).
    /// </summary>
    public partial class ReconcileRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V212_reconcile_runs.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
