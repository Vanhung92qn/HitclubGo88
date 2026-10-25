using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu's positions and bets follow their round, and a stored outcome is written once. The SQL lives in
    /// Persistence/Sql/V009_taixiu_position_guards.sql.
    /// </summary>
    public partial class TaiXiuPositionGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V009_taixiu_position_guards.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
