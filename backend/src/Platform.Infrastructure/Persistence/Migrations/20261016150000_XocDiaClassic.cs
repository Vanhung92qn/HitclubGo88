using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xóc Đĩa's classic game (gid 9) in the family's tables: its lease row and its switch, closed; a chat line names its game;
    /// a round's room and a chat line's room are one of their game's (docs/THIET-KE-XOC-DIA.md §1). The SQL lives in
    /// Persistence/Sql/V027_xocdia_classic.sql.
    /// </summary>
    public partial class XocDiaClassic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V027_xocdia_classic.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
