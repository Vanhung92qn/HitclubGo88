using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Turns the admin "auto thua" toggle into a dial: game.result_control.auto_lose_percent (0–100), the share of rounds
    /// whose result the game host forces onto the least-money side — a gentle long-term house lean rather than every round.
    /// Adds the column + CHECK + grants; the boolean auto_lose is kept for the blue/green overlap. The SQL lives in
    /// Persistence/Sql/V045_result_control_percent.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
    /// </summary>
    public partial class ResultControlPercent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V045_result_control_percent.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
