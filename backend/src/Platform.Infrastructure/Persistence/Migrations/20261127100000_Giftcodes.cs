using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Giftcodes (docs/THIET-KE-GIFTCODE.md): the campaigns, their codes, the uses and the misses, their caps as CHECKs, what never
    /// changes as assert-only triggers, the role giftcode_admin and the grants. The SQL lives in Persistence/Sql/V520_giftcode.sql.
    /// </summary>
    public partial class Giftcodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V520_giftcode.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
