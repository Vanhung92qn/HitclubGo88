using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V640's two CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: the hosts' rounds and bets go on), as V609 is to
    /// V585. The SQL lives in Persistence/Sql/V641_baucua_four_reels_validate.sql.
    /// </summary>
    public partial class BauCuaFourReelsValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V641_baucua_four_reels_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
