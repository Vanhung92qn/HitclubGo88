using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hắc Hồng 610's admin board, game.hachong_admin_table, owned by admin_board_reader, and its jackpot ask,
    /// game.admin_ask_hachong_jackpot, owned by jackpot_asker — both SECURITY DEFINER, EXECUTE for backoffice_app alone. The SQL lives in
    /// Persistence/Sql/V922_hachong_admin.sql.
    /// </summary>
    public partial class HacHongAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V922_hachong_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
