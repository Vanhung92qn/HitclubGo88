using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The slow half of V910: the lucky number's CHECK validated in a transaction of its own, so the scan does not stop the hosts. The SQL
    /// lives in Persistence/Sql/V911_baucua_mini_validate.sql.
    /// </summary>
    public partial class BauCuaMiniValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V911_baucua_mini_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
