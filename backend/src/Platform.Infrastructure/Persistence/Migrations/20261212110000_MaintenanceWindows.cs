using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B10 of the operations upgrade: the maintenance windows — a game's switch closed and opened again on a schedule, the whole site
    /// closed to every person not on the pass list (their logins ended, revoke reason 9). The SQL lives in
    /// Persistence/Sql/V561_maintenance_windows.sql.
    /// </summary>
    public partial class MaintenanceWindows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V561_maintenance_windows.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
