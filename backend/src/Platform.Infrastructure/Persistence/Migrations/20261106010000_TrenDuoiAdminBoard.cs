using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Trên Dưới's admin page redrawn (docs/THIET-KE-TREN-DUOI.md §9): the board of the game now — who plays, every card of a
    /// session, the bots apart — and the people's sessions over a span of days. Read-only definer functions and their grants.
    /// The SQL lives in Persistence/Sql/V184_trenduoi_admin_board.sql.
    /// </summary>
    public partial class TrenDuoiAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V184_trenduoi_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
