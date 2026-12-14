using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Mậu Binh ScaledScoops (2004), the Hitclub and Go88 version of Mậu Binh (docs/cong/SO-LUAT-NHOM-A.md section 13, step M4): its
    /// row of game.card_game and its switch closed, on every database. The SQL lives in Persistence/Sql/V580_maubinh_scaled_scoops.sql.
    /// </summary>
    public partial class MauBinhScaledScoops : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V580_maubinh_scaled_scoops.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
