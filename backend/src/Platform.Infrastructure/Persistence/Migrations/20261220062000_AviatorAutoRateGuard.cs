using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bet's guard holds a lost bet to its automatic rate: one the bird reached is paid, in every round. The SQL lives in
    /// Persistence/Sql/V672_aviator_auto_rate_guard.sql.
    /// </summary>
    public partial class AviatorAutoRateGuard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V672_aviator_auto_rate_guard.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
