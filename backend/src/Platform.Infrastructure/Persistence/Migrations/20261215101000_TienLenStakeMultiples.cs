using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tiến Lên StakeMultiples (3001), Miền Nam of the Hitclub and Go88 portals (docs/cong/go88/THIET-KE-BAN-CHOI.md section 4, step B5): its row
    /// of game.card_game and its switch closed, on every database. The SQL lives in Persistence/Sql/V584_tienlen_stake_multiples.sql.
    /// </summary>
    public partial class TienLenStakeMultiples : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V584_tienlen_stake_multiples.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
