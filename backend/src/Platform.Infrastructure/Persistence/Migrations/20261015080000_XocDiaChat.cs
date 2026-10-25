using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa Tứ Linh's chat, one line per row in its room (docs/THIET-KE-XOC-DIA.md §10). The SQL lives in
    /// Persistence/Sql/V025_xocdia_chat.sql.
    /// </summary>
    public partial class XocDiaChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V025_xocdia_chat.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
