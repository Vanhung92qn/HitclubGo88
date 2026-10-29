using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lo De's admin (docs/THIET-KE-LO-DE.md §11, §20): Lo De Nhanh's (303) set result — its table and its one writer,
    /// result_setter's — and the board the admin page reads of 302 and 303, admin_board_reader's. The SQL lives in
    /// Persistence/Sql/V133_lode_admin.sql.
    /// </summary>
    public partial class LoDeAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V133_lode_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: draws hold money's history.");
        }
    }
}
