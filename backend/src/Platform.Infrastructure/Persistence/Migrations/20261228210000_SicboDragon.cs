using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sicbo Dragon under the canonical id 2407 (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md): its switch, closed, and its lease row. The
    /// family's second version brings no table and no account kind of its own. The SQL lives in Persistence/Sql/V1005_sicbo_dragon.sql.
    /// </summary>
    public partial class SicboDragon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1005_sicbo_dragon.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
