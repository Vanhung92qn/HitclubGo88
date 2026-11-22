using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The bank the client's deposit screen shows (docs/THIET-KE-NAP-RUT.md §4): its name, account holder, number, branch and note move
    /// into game.money_request_settings so the admin configures them, no "xu ảo" label on the client. The SQL lives in
    /// Persistence/Sql/V477_money_request_bank.sql.
    /// </summary>
    public partial class MoneyRequestBank : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V477_money_request_bank.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
