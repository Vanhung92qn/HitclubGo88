using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lô Đề (302) on the generation-B wire (the owner's decision of 2026-12-27, "nối với client hai cổng để hoạt động"): a number of its own
    /// for every station — the Go88 and Hitclub clients name a station by a number and compare it with === —, and 302's Central and South
    /// catalog renamed to the words those clients look its sub-modes up by. No ticket, draw or sheet is touched; prices stay.
    /// The SQL lives in Persistence/Sql/V851_lode_classic_gen_b.sql.
    /// </summary>
    public partial class LoDeClassicGenB : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V851_lode_classic_gen_b.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
