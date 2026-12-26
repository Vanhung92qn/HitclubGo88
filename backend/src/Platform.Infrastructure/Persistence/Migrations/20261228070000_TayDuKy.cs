using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tay Du Ky (606), the slot the Hitclub and Go88 clients call 218 (docs/cong/go88/HOP-DONG-SLOT-LON.md section 4): its three jackpots and its
    /// switch closed, on every database. The SQL lives in Persistence/Sql/V870_tayduky.sql.
    /// </summary>
    public partial class TayDuKy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V870_tayduky.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
