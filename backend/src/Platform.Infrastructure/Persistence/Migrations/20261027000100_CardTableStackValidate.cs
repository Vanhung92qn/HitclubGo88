using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The slow half of the table stack's migration, in a transaction of its own: the checks V050 added NOT VALID are
    /// validated without stopping the round tables' writers, and the index of a player's sittings is built. The SQL lives
    /// in Persistence/Sql/V059_card_table_stack_validate.sql (docs/THIET-KE-VI-BAN.md).
    /// </summary>
    public partial class CardTableStackValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V059_card_table_stack_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
