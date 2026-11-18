using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane, C3: an operator's void of a live round nothing else will end (live-void) — the void reason 4 (operator) in
    /// <c>ck_live_bet_round_void_reason</c>. The SQL lives in Persistence/Sql/V358_live_operator_void.sql.
    /// </summary>
    public partial class LiveOperatorVoid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V358_live_operator_void.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
