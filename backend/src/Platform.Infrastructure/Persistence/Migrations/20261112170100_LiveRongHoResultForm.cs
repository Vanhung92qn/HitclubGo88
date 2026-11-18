using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Live core lane (docs/THIET-KE-LIVE.md §4.3): Rồng Hổ C5 (320) results kept in one form, the winning gate alone — the rows the
    /// history wrote with the two cards rewritten, and the conflicts that were only the two forms of one winner dropped. No money
    /// rests on these rows. The SQL lives in Persistence/Sql/V354_live_rongho_result_form.sql.
    /// </summary>
    public partial class LiveRongHoResultForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V354_live_rongho_result_form.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
