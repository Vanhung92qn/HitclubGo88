using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cào Rùa (604), a family Sunwin has not, for the gen-B portals (docs/cong/go88/HOP-DONG-CAO-RUA.md section 16, R5): its row of
    /// game.card_game (the house pays three stakes at most) and its switch closed, on every database. The SQL lives in
    /// Persistence/Sql/V763_cao_rua.sql.
    /// </summary>
    public partial class CaoRuaTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V763_cao_rua.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
