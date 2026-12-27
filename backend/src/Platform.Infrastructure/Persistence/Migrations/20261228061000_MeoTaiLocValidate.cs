using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V860's widened CHECK on game.slot_spin validated in a transaction of its own (SHARE UPDATE EXCLUSIVE: the slots' spins go on), as
    /// V804 is to V803. The SQL lives in Persistence/Sql/V861_meotailoc_validate.sql.
    /// </summary>
    public partial class MeoTaiLocValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V861_meotailoc_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
