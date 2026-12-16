using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bet's guard fixes a bet's automatic rate once it leaves open — cashed out, lost or refunded —: a loss cannot clear or move the
    /// rate V672 reads. The SQL lives in Persistence/Sql/V673_aviator_auto_rate_kept.sql.
    /// </summary>
    public partial class AviatorAutoRateKept : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V673_aviator_auto_rate_kept.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
