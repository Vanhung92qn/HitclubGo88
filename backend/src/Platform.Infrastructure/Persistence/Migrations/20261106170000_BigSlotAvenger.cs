using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Avenger (218), the third big slot (docs/THIET-KE-SLOT-LON.md section 17): its jackpots and its switch closed. The SQL lives in
    /// Persistence/Sql/V224_avenger.sql.
    /// </summary>
    public partial class BigSlotAvenger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V224_avenger.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
