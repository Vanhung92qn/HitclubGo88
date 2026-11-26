using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Every attempt of the ledger's compaction, written down for the admin's page "Bảo trì" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §14):
    /// report.compaction_attempt and the one function the runtime role writes it through. The SQL lives in
    /// Persistence/Sql/V514_compaction_attempt.sql.
    /// </summary>
    public partial class CompactionAttempt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V514_compaction_attempt.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
