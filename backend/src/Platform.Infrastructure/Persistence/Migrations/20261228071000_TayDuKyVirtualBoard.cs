using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tây Du Ký 606 shows virtual pops in its jackpot history, as 2202 and 2204 do since V996 (chat 32, 2026-12-27). The SQL lives in
    /// Persistence/Sql/V871_tayduky_virtual_board.sql.
    /// </summary>
    public partial class TayDuKyVirtualBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V871_tayduky_virtual_board.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
