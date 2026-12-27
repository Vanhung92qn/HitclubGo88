using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lô Đề (302)'s draws not settled yet, number by number, for the admin page: one read-only function that gives its tickets grouped —
    /// same catalog row, kind, numbers and price, one row —, which is all Games.LoDe.Exposure needs to map a draw's money before the state
    /// draws it. No table, column or trigger is touched; the mapping itself stays in the rules.
    /// The SQL lives in Persistence/Sql/V852_lode_classic_exposure.sql.
    /// </summary>
    public partial class LoDeClassicExposure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V852_lode_classic_exposure.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
