using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's list of a campaign's codes says who took each code and when (docs/THIET-KE-GIFTCODE.md §9): one read function of
    /// admin_board_reader replaced. The SQL lives in Persistence/Sql/V522_giftcode_codes_taken_by.sql.
    /// </summary>
    public partial class GiftcodeCodesTakenBy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V522_giftcode_codes_taken_by.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
