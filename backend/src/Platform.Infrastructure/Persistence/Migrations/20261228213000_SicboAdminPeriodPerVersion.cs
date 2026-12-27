using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin board's span of days reads the Sicbo version it is asked about, not 407 whatever it is asked (ticket 37;
    /// docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §11). The SQL lives in
    /// Persistence/Sql/V1008_sicbo_admin_period_per_version.sql.
    /// </summary>
    public partial class SicboAdminPeriodPerVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1008_sicbo_admin_period_per_version.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
