using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The big slots on the mini slots' admin page (docs/THIET-KE-SLOT-LON.md section 9, Q13): a game's X2 lose lever, and the
    /// readers of the page replaced so a free spin, a bonus round and an X2 gamble are counted as the money moved. The SQL lives in
    /// Persistence/Sql/V222_bigslot_admin.sql.
    /// </summary>
    public partial class BigSlotAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V222_bigslot_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
