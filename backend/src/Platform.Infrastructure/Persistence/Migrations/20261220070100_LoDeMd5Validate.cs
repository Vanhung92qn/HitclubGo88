using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V680's CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: the hosts' sales, closes and settlements go on), as
    /// V609 is to V585. The SQL lives in Persistence/Sql/V681_lode_md5_validate.sql.
    /// </summary>
    public partial class LoDeMd5Validate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V681_lode_md5_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
