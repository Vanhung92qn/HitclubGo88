using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V712's CHECK of the bonus cells' profit validated in a transaction of its own (SHARE UPDATE EXCLUSIVE: the hosts' rounds go on), as
    /// V711 is to V710. The SQL lives in Persistence/Sql/V713_baucua_bonus_profit_validate.sql.
    /// </summary>
    public partial class BauCuaBonusProfitValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V713_baucua_bonus_profit_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
