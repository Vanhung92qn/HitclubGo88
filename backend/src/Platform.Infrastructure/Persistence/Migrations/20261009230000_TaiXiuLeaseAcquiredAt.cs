using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// When Tài Xỉu's lease was taken, for the rule "a round whose close no driver was present for is refunded". The SQL
    /// lives in Persistence/Sql/V010_taixiu_lease_acquired_at.sql.
    /// </summary>
    public partial class TaiXiuLeaseAcquiredAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V010_taixiu_lease_acquired_at.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
