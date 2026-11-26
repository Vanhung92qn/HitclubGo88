using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Nine of the tables P7b deletes from every night — the lead's list — vacuumed once 2 % of them is dead (docs/THIET-KE-VONG-DOI-DU-LIEU.md
    /// §6.6, step 13): autovacuum_vacuum_scale_factor 0.02. The SQL lives in Persistence/Sql/V511_autovacuum_daily_deletes.sql.
    /// </summary>
    public partial class AutovacuumDailyDeletes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V511_autovacuum_daily_deletes.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
