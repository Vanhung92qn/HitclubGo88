using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Baccarat Classic under the canonical id 2420 (docs/cong/go88/HOP-DONG-BACCARAT-3997.md): its switch, closed, and its lease row. The
    /// version this line plays brings no table and no account kind of its own; what it does bring is its own paytable and its own deck count,
    /// and those live in the code (Games.Baccarat.BaccaratVariants). The SQL lives in Persistence/Sql/V1040_baccarat_classic.sql.
    /// </summary>
    public partial class BaccaratClassic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1040_baccarat_classic.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
