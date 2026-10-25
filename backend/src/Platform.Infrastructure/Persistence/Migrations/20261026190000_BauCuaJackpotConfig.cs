using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sets the Bầu Cua jackpot pool seeds and caps to the owner's values (Lộc Thú 50,000,000 / unlimited; thường
    /// 5,000,000 / unlimited). A data UPDATE of game.jackpot_pool only. The SQL lives in
    /// Persistence/Sql/V049_baucua_jackpot_config.sql.
    /// </summary>
    public partial class BauCuaJackpotConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V049_baucua_jackpot_config.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
