using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's virtual pops (docs/THIET-KE-BAN-CA.md section 12.3): game.banca_virtual_board, both jackpot rooms' switches on, its
    /// setter (result_setter's) and its read for the admin page (admin_board_reader's). The SQL lives in
    /// Persistence/Sql/V347_banca_virtual_board.sql.
    /// </summary>
    public partial class BanCaVirtualBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V347_banca_virtual_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
