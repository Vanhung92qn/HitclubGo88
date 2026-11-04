using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's card games section, step 5: a table watched live (its record so far written by its host while the page
    /// asks), an operator's close of a table, and an order of a round's void the worker carries out; three definer
    /// functions owned by the NOLOGIN card_table_actor. The SQL lives in Persistence/Sql/V211_card_admin_actions.sql
    /// (docs/THIET-KE-ADMIN-GAME-BAI.md §7).
    /// </summary>
    public partial class CardAdminActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V211_card_admin_actions.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
