using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phỏm RisingEats (2008), the Hitclub and Go88 version of Phỏm (docs/cong/SO-LUAT-NHOM-A.md section 17, step 3): its row of
    /// game.card_game and its switch closed, on every database. The SQL lives in Persistence/Sql/V579_phom_rising_eats.sql.
    /// </summary>
    public partial class PhomRisingEats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V579_phom_rising_eats.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
