using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sun Rong's jackpot (model A version 2, P8, LAB): the ask owned by jackpot_asker, the guard of a pop of 501, the round's guard
    /// with the jackpot and the board with the pool; functions, one trigger and grants, no lock a running round holds for long. The SQL
    /// lives in Persistence/Sql/V233_sunrong_jackpot.sql.
    /// </summary>
    public partial class SunRongJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V233_sunrong_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
