using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's page "Bảo trì" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15): backoffice_app reads the newest runs of the ledger's
    /// compaction and of the data retention. The SQL lives in Persistence/Sql/V513_maintenance_page.sql.
    /// </summary>
    public partial class MaintenancePage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V513_maintenance_page.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
