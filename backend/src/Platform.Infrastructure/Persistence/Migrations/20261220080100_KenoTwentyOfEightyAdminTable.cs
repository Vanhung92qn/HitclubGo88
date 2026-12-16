using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Keno 2415's admin board (step K7): game.keno_twenty_of_eighty_admin_table, read only, owned by admin_board_reader, as Keno 415's
    /// (V242). The SQL lives in Persistence/Sql/V691_keno_twenty_of_eighty_admin_table.sql.
    /// </summary>
    public partial class KenoTwentyOfEightyAdminTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V691_keno_twenty_of_eighty_admin_table.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
