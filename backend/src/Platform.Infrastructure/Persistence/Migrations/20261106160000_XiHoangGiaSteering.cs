using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xi Dach's levers on the dealer's cards (docs/THIET-KE-XI-HOANG-GIA.md section 18): a steered round stays steered, the admin's set
    /// result of a table for its next deal, and the function that writes it, owned by the NOLOGIN result_setter. The P7b compaction is
    /// untouched: the set result holds no foreign key to the rounds it deletes. The SQL lives in Persistence/Sql/V262_xihoanggia_steering.sql.
    /// </summary>
    public partial class XiHoangGiaSteering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V262_xihoanggia_steering.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
