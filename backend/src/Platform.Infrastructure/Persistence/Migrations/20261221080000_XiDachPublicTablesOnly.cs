using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Dách plays public tables alone: changes nothing, refused while a solo table, a solo round, or a hand, a bet or a move on a hand
    /// other than 0 is in the database — the family's code from this version would read it as a public one. The SQL lives in
    /// Persistence/Sql/V737_xidach_public_tables_only.sql.
    /// </summary>
    public partial class XiDachPublicTablesOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V737_xidach_public_tables_only.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
