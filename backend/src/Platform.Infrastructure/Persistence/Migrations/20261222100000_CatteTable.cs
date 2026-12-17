using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Catte (5003), a family Sunwin has not, for the gen-B portals (docs/cong/go88/HOP-DONG-CATTE.md section 16, C5): its row of
    /// game.card_game and its switch closed, on every database. The SQL lives in Persistence/Sql/V760_catte.sql.
    /// </summary>
    public partial class CatteTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V760_catte.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
