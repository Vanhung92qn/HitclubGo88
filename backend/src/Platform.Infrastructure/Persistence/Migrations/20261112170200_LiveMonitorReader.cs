using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane (docs/THIET-KE-LIVE.md §4.7 (a)): the live monitor's own login role, live_monitor_reader — read-only,
    /// <c>SELECT</c> on <c>game.live_round</c> alone, lowered, bounded, created without a password (the migrator sets or clears
    /// it). The SQL lives in Persistence/Sql/V355_live_monitor_reader.sql.
    /// </summary>
    public partial class LiveMonitorReader : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V355_live_monitor_reader.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
