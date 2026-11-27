using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's giftcode functions (docs/THIET-KE-GIFTCODE.md §8): the writes owned by giftcode_admin, the reads owned by
    /// admin_board_reader. The SQL lives in Persistence/Sql/V521_giftcode_admin.sql.
    /// </summary>
    public partial class GiftcodeAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V521_giftcode_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
