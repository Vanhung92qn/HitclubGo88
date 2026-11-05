using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Trên Dưới's admin board redrawn (docs/THIET-KE-TREN-DUOI.md section 9): who plays, every card of a session, the day by the
    /// hour. One read-only definer function replaced, and its grants. The SQL lives in Persistence/Sql/V183_trenduoi_admin_board.sql.
    /// </summary>
    public partial class TrenDuoiAdminBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V183_trenduoi_admin_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
