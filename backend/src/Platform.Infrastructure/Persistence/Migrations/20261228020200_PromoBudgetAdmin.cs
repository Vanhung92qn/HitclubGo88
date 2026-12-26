using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The promotion budget at the admin panel (ticket 06 item 3): backoffice_app's INSERT of a move and nothing else of it,
    /// admin_board_reader's reads of the budget and of the moves, and the index the worker's pass reads the waiting ones from. The SQL
    /// lives in Persistence/Sql/V842_promo_budget_admin.sql.
    /// </summary>
    public partial class PromoBudgetAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V842_promo_budget_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
