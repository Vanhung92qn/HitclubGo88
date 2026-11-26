using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// What the VPS's nightly maintenance saw (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14): report.host_check, written only through
    /// report.record_host_check (host_reporter, EXECUTE for the runtime role). The SQL lives in Persistence/Sql/V512_host_check.sql.
    /// </summary>
    public partial class HostCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V512_host_check.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
