using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Aviator's jackpot (model A, version 2): the pool's row, two columns with constant defaults, a CHECK added NOT VALID then
    /// validated, the round's and the bet's guards and the admin's crash lever and board replaced, the admin's ask; no lock a running
    /// round holds for long. The SQL lives in Persistence/Sql/V203_aviator_jackpot.sql.
    /// </summary>
    public partial class AviatorJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V203_aviator_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
