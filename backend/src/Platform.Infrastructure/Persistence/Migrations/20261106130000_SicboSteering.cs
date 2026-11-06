using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo's levers at the close (docs/THIET-KE-SICBO-ADMIN.md section 3.1): a round's close may steer it, keeping what it was
    /// drawn with; the admin's set result for one round, and the function that writes it. The SQL lives in
    /// Persistence/Sql/V300_sicbo_steering.sql.
    /// </summary>
    public partial class SicboSteering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V300_sicbo_steering.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
