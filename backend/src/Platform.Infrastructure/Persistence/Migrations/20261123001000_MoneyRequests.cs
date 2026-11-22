using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Money adjustments, phase 2 (docs/THIET-KE-NAP-RUT.md §4): a player's request from the client, an admin's decision, the hold of a
    /// withdrawal (account kind 91) and the rules a request is admitted under. The SQL lives in
    /// Persistence/Sql/V476_money_requests.sql.
    /// </summary>
    public partial class MoneyRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V476_money_requests.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
