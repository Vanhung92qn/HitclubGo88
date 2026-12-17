using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bát Môn 5001 (a new family, the Hitclub and Go88 vgmn_99; step B2 of the lane's plan, the lead 2026-12-17): its rounds — with their
    /// result and X2 cells, written at the close —, positions, bets and pending set results, escrow kind 77, its lease row, its switch
    /// closed and its jackpot pool, on every database. The SQL lives in Persistence/Sql/V750_batmon.sql.
    /// </summary>
    public partial class BatMon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V750_batmon.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
