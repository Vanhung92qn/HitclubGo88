using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Trên Dưới's bots (docs/THIET-KE-TREN-DUOI.md §16): their switch, the admin's orders that a bot pop a jackpot, the order a
    /// session was opened for. The SQL lives in Persistence/Sql/V183_trenduoi_bots.sql.
    /// </summary>
    public partial class TrenDuoiBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V183_trenduoi_bots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
