using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Number Game 609's admin board read (ticket 21 of round 4, step 6): one read-only SECURITY DEFINER window for the chỉnh cầu page
    /// — a table's newest round with its three windows, its money by gate, its real bettors, its last settled rounds and its pending
    /// set result. The SQL lives in Persistence/Sql/V902_number_game_admin_table.sql.
    /// </summary>
    public partial class NumberGameAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V902_number_game_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
