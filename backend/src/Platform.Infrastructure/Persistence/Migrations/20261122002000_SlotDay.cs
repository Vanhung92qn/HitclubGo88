using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The slot games' daily summary, kept for good (docs/THIET-KE-ADMIN-SLOT.md section 6, owner S4): report.slot_day, its game rows and its
    /// builds, and the builder the worker runs, owned by ledger_compactor. The SQL lives in Persistence/Sql/V472_slot_day.sql.
    /// </summary>
    public partial class SlotDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V472_slot_day.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
