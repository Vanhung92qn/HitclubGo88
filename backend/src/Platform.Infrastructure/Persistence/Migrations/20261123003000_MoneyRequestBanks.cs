using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Many banks on the client's cashier, the player's choice recorded, the VietQR (docs/THIET-KE-NAP-RUT.md §8): one row per bank the
    /// admin configured (game.money_request_bank), the bank on each player's request, the settings write back to the rules. The SQL lives
    /// in Persistence/Sql/V478_money_request_banks.sql.
    /// </summary>
    public partial class MoneyRequestBanks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V478_money_request_banks.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
