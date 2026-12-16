using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua Bonus (3012), the Hitclub and Go88 Bầu Cua Bonus (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md): its lease row and its switch
    /// closed; a round's bonus cells — three arrays decided at the close, never before, kept once decided —, their CHECKs added NOT VALID
    /// (no scan under the lock; V711 validates them) and their assert-only trigger. The SQL lives in Persistence/Sql/V710_baucua_bonus.sql.
    /// </summary>
    public partial class BauCuaBonus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V710_baucua_bonus.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
