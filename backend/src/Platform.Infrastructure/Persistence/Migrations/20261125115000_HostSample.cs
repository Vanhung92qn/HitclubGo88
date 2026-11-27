using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// What the machine is doing, a sample a minute (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): report.host_sample, written only through
    /// report.record_host_sample (host_sampler, EXECUTE for the runtime role), kept seven days by the data retention's
    /// report.prune_host_sample (retention_pruner), read by the admin's page "Máy chủ". The SQL lives in Persistence/Sql/V515_host_sample.sql.
    /// </summary>
    public partial class HostSample : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V515_host_sample.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
