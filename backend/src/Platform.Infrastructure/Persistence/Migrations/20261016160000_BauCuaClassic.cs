using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bau Cua Classic (gid 12): its lease row and its switch, inserted closed (docs/THIET-KE-BAU-CUA.md §12). The SQL lives in
    /// Persistence/Sql/V028_baucua_classic.sql.
    /// </summary>
    public partial class BauCuaClassic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V028_baucua_classic.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
