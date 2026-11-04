using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Trên Dưới's levers (docs/THIET-KE-TREN-DUOI.md section 9): the card an admin sets for a player's next guess, the amount a
    /// jackpot is to be set to, and the admin board. The SQL lives in Persistence/Sql/V182_trenduoi_admin.sql.
    /// </summary>
    public partial class TrenDuoiAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V182_trenduoi_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
