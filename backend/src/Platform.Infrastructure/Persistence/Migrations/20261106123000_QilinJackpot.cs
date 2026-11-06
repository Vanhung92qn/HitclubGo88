using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Qilin's jackpot (model A version 2, lab): the pool row, the ask owned by jackpot_asker, the guard of a pop of 508, the round's guard
    /// with the jackpot and the board with the pool. The SQL lives in Persistence/Sql/V293_qilin_jackpot.sql.
    /// </summary>
    public partial class QilinJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V293_qilin_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
