using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A Sicbo round's key_r may be seven characters, the dice in brackets, as Sicbo Dragon commits to them (ticket 37;
    /// docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §7.2-7.3). The SQL lives in
    /// Persistence/Sql/V1007_sicbo_bracketed_key_r.sql.
    /// </summary>
    public partial class SicboBracketedKeyR : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1007_sicbo_bracketed_key_r.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
