using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bầu Cua Mini 4012 (the generation-B clients' ktmn_5998): the round's lucky number, the game's lease row, its switch CLOSED and its
    /// jackpot pool. The SQL lives in Persistence/Sql/V910_baucua_mini.sql.
    /// </summary>
    public partial class BauCuaMini : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V910_baucua_mini.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
