using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Relaxes Bầu Cua's result-immutability trigger so the game host may force a round's result at the close (admin
    /// set-result / auto-lose, LAB) — the result may change only in the 1 -> 2 close transition, and stays immutable once
    /// the round is closed. A CREATE OR REPLACE of one assert-only trigger function; no new object, no lock a running
    /// round holds. The SQL lives in Persistence/Sql/V046_baucua_result_override.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
    /// </summary>
    public partial class BauCuaResultOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V046_baucua_result_override.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
