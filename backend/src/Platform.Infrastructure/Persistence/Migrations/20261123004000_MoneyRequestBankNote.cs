using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The player reads "tiền", never "xu", and nothing of an approval (docs/THIET-KE-NAP-RUT.md §9): a bank row still holding V477's default
    /// note gets an empty one. Data only. The SQL lives in Persistence/Sql/V479_money_request_bank_note.sql.
    /// </summary>
    public partial class MoneyRequestBankNote : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V479_money_request_bank_note.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
