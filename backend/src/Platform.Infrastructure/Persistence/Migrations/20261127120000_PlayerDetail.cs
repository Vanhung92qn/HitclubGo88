using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's player detail page, part A (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): read functions of admin_board_reader and an
    /// index on the audit trail's target. The SQL lives in Persistence/Sql/V540_player_detail.sql.
    /// </summary>
    public partial class PlayerDetail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V540_player_detail.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
