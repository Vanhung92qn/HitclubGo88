using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Than Tai WildPops (2204), the Hitclub and Go88 version of Than Tai (docs/cong/SO-LUAT-NHOM-A.md section 22): its three jackpots and its switch
    /// closed, on every database. The SQL lives in Persistence/Sql/V608_thantai_wild_pops.sql.
    /// </summary>
    public partial class ThanTaiWildPops : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V608_thantai_wild_pops.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
